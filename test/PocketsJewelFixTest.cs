// Offline-Pruefung von PoV Pockets Jewel Fix unter .NET Framework statt Unity-Mono (Muster: PoVUniqueJewels\test).
// Echt laufen dabei: PoVs Jewels.Give / Gem.ApplyTo / Jewels.Pack (aus der echten PathOfValheiman.dll, von Harmony gepatcht),
// Valheims Inventory.AddItem(ItemData) und ItemData.Clone, PoV Pockets' PocketStore.Clone und seine Patch-Klasse
// AutoStore+AddItemPatch (nur eingehaengt, nicht ausgefuehrt), unser Plugin.
// Ersatz (weil sie Unity brauchen): Inventory.AddItem(Name, ...) (Instantiate) und das Einlagern von PoV Pockets
// (seine Taschen brauchen Player, Config und UI). Der Ersatz bildet nach, was das IL zeigt: frischer Gegenstand mit
// eigenem Wurf, dann AddItem(ItemData); Pockets' Prefix (Prioritaet 600) legt eine Kopie ab und ueberspringt das Original.
// Aufruf: PocketsJewelFixTest.exe "<dirs;...>" <PathOfValheiman.dll> <PoVPocketsJewelFix.dll> <PoVPockets.dll> [<Filter,...>]
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using HarmonyLib;

// Eigene Klasse: die Aufloesung der Assemblies muss haengen, bevor ein Typ mit Valheim-Feldern geladen wird.
static class Boot
{
    static string[] dirs;
    static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

    static int Main(string[] a)
    {
        dirs = a[0].Split(';');
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        return Start(a);
    }

    static int Start(string[] a) { return PocketsJewelFixTest.Run(a); }

    static Assembly Resolve(object s, ResolveEventArgs e)
    {
        string simple = new AssemblyName(e.Name).Name;
        Assembly got;
        if (loaded.TryGetValue(simple, out got)) return got;
        foreach (string d in dirs)
        {
            string p = Path.Combine(d, simple + ".dll");
            if (!File.Exists(p)) continue;
            // Testkopien (client-*/server-*) nur als Bytes laden: keine Dateisperre, waehrend andere dort arbeiten.
            got = Regex.IsMatch(p, @"\\(client|server)-[^\\]+\\", RegexOptions.IgnoreCase) ? Assembly.Load(File.ReadAllBytes(p)) : Assembly.LoadFrom(p);
            loaded[simple] = got;
            return got;
        }
        return null;
    }
}

static class PocketsJewelFixTest
{
    const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const string PocketsId = "local.PoVPockets";
    const string OurId = "senfdeckel.povpocketsjewelfix";

    static Assembly pov, our, pockets;
    static readonly List<string> errors = new List<string>();
    static readonly List<string> infos = new List<string>();
    static readonly List<string> warns = new List<string>();

    static Type tFix, tRefs, tJewels, tGem, tKind;
    static MethodInfo give, pack, addItem, addByName, pocketsClone;

    public static int Run(string[] a)
    {
        try
        {
            pov = Assembly.LoadFrom(a[1]);
            our = Assembly.LoadFrom(a[2]);
            pockets = Assembly.Load(File.ReadAllBytes(a[3]));     // ohne Dateisperre in der Testkopie
            string[] filter = a.Length > 4 ? a[4].Split(',') : new[] { "*" };
            Setup();
            int ran = 0;
            foreach (MethodInfo m in typeof(PocketsJewelFixTest).GetMethods(S))
            {
                if (!m.Name.StartsWith("T_")) continue;
                string name = m.Name.Substring(2);
                if (!Matches(filter, name)) continue;
                ran++;
                System.Console.WriteLine("== " + name);
                try { ResetWorld(); m.Invoke(null, null); }
                catch (TargetInvocationException e) { Fail(name + ": Ausnahme " + Inner(e)); System.Console.WriteLine("    STACK " + Deepest(e).StackTrace); }
                catch (Exception e) { Fail(name + ": Ausnahme " + Inner(e)); }
                finally { Teardown(); }
            }
            System.Console.WriteLine("ERGEBNIS: " + ran + " Tests, " + checks + " Pruefungen, " + errors.Count + " FAIL");
            foreach (string e in errors) System.Console.WriteLine("FAIL " + e);
            return errors.Count == 0 && ran > 0 ? 0 : 1;
        }
        catch (Exception e) { System.Console.WriteLine("FEHLER " + e); return 2; }
    }

    static bool Matches(string[] filter, string name)
    {
        foreach (string f in filter)
            if (Regex.IsMatch(name, "^" + Regex.Escape(f.Trim()).Replace("\\*", ".*") + "$")) return true;
        return false;
    }

    static Exception Deepest(Exception e) { while (e.InnerException != null) e = e.InnerException; return e; }
    static string Inner(Exception e) { e = Deepest(e); return e.GetType().Name + ": " + e.Message; }

    static int checks;
    static void Check(bool ok, string what)
    {
        checks++;
        System.Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) errors.Add(what);
    }
    static void Fail(string what) { Check(false, what); }

    // ------------------------------------------------------------------ Aufbau

    static void Setup()
    {
        tFix = our.GetType("Senfdeckel.PoVPocketsJewelFix.Fix", true);
        tRefs = our.GetType("Senfdeckel.PoVPocketsJewelFix.Refs", true);
        tJewels = pov.GetType("PassiveTree.Jewels", true);
        tGem = pov.GetType("PassiveTree.Jewels+Gem", true);
        tKind = pov.GetType("PassiveTree.Jewels+Kind", true);
        give = tJewels.GetMethod("Give", S);
        pack = tJewels.GetMethod("Pack", S);
        addItem = typeof(Inventory).GetMethod("AddItem", new Type[] { typeof(ItemDrop.ItemData) });
        foreach (MethodInfo m in typeof(Inventory).GetMethods(I))
            if (m.Name == "AddItem" && m.GetParameters().Length == 10 && m.GetParameters()[0].ParameterType == typeof(string)) addByName = m;
        pocketsClone = pockets.GetType("PoVPockets.PocketStore", true).GetMethod("Clone", S);
        tFix.GetField("Info").SetValue(null, (Action<string>)delegate(string s) { infos.Add(s); System.Console.WriteLine("    [Info] " + s); });
        tFix.GetField("Warn").SetValue(null, (Action<string>)delegate(string s) { warns.Add(s); System.Console.WriteLine("    [Warning] " + s); });
        tFix.GetField("PrefabNameOf").SetValue(null, (Func<ItemDrop.ItemData, string>)delegate(ItemDrop.ItemData it)
        {
            string n; return prefabNames.TryGetValue(it, out n) ? n : null;
        });
        Type povPlugin = pov.GetType("PassiveTree.Plugin", false);
        FieldInfo povLog = povPlugin != null ? povPlugin.GetField("Log", S) : null;
        if (povLog != null && povLog.GetValue(null) == null) povLog.SetValue(null, new BepInEx.Logging.ManualLogSource("PoV"));
    }

    // Welt eines Tests
    static Harmony hWorld, hPockets, hFix;
    static object refs;
    static Player player;
    static Inventory inv, pocket, otherInv;
    static bool storeOn, fixEnabled;
    static Func<Inventory, string, ItemDrop.ItemData> byName;
    static readonly Dictionary<ItemDrop.ItemData, string> prefabNames = new Dictionary<ItemDrop.ItemData, string>();
    static readonly List<ItemDrop.ItemData> fresh = new List<ItemDrop.ItemData>();
    static int freshSeed;

    static void ResetWorld()
    {
        infos.Clear(); warns.Clear(); prefabNames.Clear(); fresh.Clear(); freshSeed = 0;
        inv = new Inventory("Inventory", null, 8, 4);
        pocket = new Inventory("Pocket", null, 4, 2);
        otherInv = new Inventory("Chest", null, 4, 2);
        player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
        typeof(UnityEngine.Object).GetField("m_CachedPtr", I).SetValue(player, new IntPtr(1));   // "lebt" fuer PoVs p == null
        typeof(Humanoid).GetField("m_inventory", I).SetValue(player, inv);
        storeOn = true; fixEnabled = true;
        byName = VanillaByName;
        tFix.GetField("IsEnabled").SetValue(null, (Func<bool>)delegate { return fixEnabled; });
        foreach (string c in new[] { "Gives", "Applied", "InPocket", "InInventory", "NotTaken", "NoData" }) tFix.GetField(c).SetValue(null, 0);
        hWorld = new Harmony("test.world");
        hWorld.Patch(addByName, prefix: new HarmonyMethod(typeof(PocketsJewelFixTest).GetMethod("AddByNameStub", S)));
        hPockets = null; hFix = null; refs = null;
    }

    static void Teardown()
    {
        if (hFix != null) { tFix.GetMethod("Uninstall").Invoke(null, new object[] { hFix }); hFix = null; }
        if (hPockets != null) { hPockets.UnpatchSelf(); hPockets = null; }
        if (hWorld != null) { hWorld.UnpatchSelf(); hWorld = null; }
    }

    // Ersatz fuer Valheims Inventory.AddItem(Name, ..., 10 Parameter).
    static bool AddByNameStub(Inventory __instance, string __0, ref ItemDrop.ItemData __result)
    {
        __result = byName(__instance, __0);
        return false;
    }

    // Wie Valheim: nicht stapelbar und kein freier Platz -> null, ohne AddItem(ItemData); sonst frischer Gegenstand.
    static ItemDrop.ItemData VanillaByName(Inventory target, string name)
    {
        if (target.GetEmptySlots() <= 0) return null;
        ItemDrop.ItemData it = Fresh(name);
        return target.AddItem(it) ? it : null;
    }

    // Frischer Gegenstand, wie er aus Instantiate kommt: PoV hat ihn in ItemDrop.Awake schon gewuerfelt (anderer Wurf,
    // ohne pt.ilvl und pt.born), wie im Spiel am 07.12.2026 gemessen.
    static ItemDrop.ItemData Fresh(string name)
    {
        ItemDrop.ItemData it = new ItemDrop.ItemData();
        it.m_shared = (ItemDrop.ItemData.SharedData)FormatterServices.GetUninitializedObject(typeof(ItemDrop.ItemData.SharedData));
        it.m_shared.m_name = "$item_" + name;
        it.m_shared.m_maxStackSize = 1;
        it.m_shared.m_weight = 0.1f;
        it.m_stack = 1; it.m_quality = 1;
        freshSeed++;
        it.m_customData = new Dictionary<string, string>();
        it.m_customData["pt.loot"] = "unique.stat=-0.79" + freshSeed.ToString("00") + "@ResistancePct|Flat|Elemental;sfu.res-cap-highest=4";
        it.m_customData["pt.unique.rules"] = "fresh" + freshSeed;
        prefabNames[it] = name;
        fresh.Add(it);
        return it;
    }

    // Ersatz fuer PoV Pockets' AutoStore+AddItemPatch.Prefix (gleiche Signatur, gleiche Prioritaet, gleiche Harmony-Id):
    // Kopie ueber Pockets' eigenes PocketStore.Clone in die Tasche, Original ueberspringen.
    static void StoreStandIn(Inventory __instance, ItemDrop.ItemData item, ref bool __result, ref bool __runOriginal)
    {
        if (!__runOriginal || item == null) return;
        if (!storeOn || !ReferenceEquals(__instance, inv) || __instance.ContainsItem(item)) return;
        ItemDrop.ItemData copy = (ItemDrop.ItemData)pocketsClone.Invoke(null, new object[] { item });
        copy.m_stack = 1;
        pocket.GetAllItems().Add(copy);
        prefabNames[copy] = prefabNames.ContainsKey(item) ? prefabNames[item] : null;
        __result = true;
        __runOriginal = false;
    }

    static void InstallPocketsStandIn(int priority)
    {
        hPockets = new Harmony(PocketsId);
        HarmonyMethod hm = new HarmonyMethod(typeof(PocketsJewelFixTest).GetMethod("StoreStandIn", S));
        hm.priority = priority;
        hPockets.Patch(addItem, prefix: hm);
    }

    static object ResolveRefs(Assembly asm, List<string> missing)
    {
        return tRefs.GetMethod("Resolve", S).Invoke(null, new object[] { asm, missing });
    }

    static bool InstallFix(out string why)
    {
        if (refs == null) refs = ResolveRefs(pov, new List<string>());
        hFix = new Harmony(OurId);
        object[] args = new object[] { hFix, refs, PocketsId, null };
        bool ok = (bool)tFix.GetMethod("Install").Invoke(null, args);
        why = (string)args[3];
        if (!ok) hFix = null;
        return ok;
    }

    static void InstallFix()
    {
        string why;
        if (!InstallFix(out why)) throw new Exception("Install fehlgeschlagen: " + why);
    }

    static int Counter(string name) { return (int)tFix.GetField(name).GetValue(null); }

    static object Gem(string kindId, Dictionary<string, string> data)
    {
        object kind = FormatterServices.GetUninitializedObject(tKind);
        tKind.GetField("Id").SetValue(kind, kindId);
        object gem = Activator.CreateInstance(tGem);
        tGem.GetField("Kind").SetValue(gem, kind);
        tGem.GetField("Data").SetValue(gem, data == null ? "" : (string)pack.Invoke(null, new object[] { data }));
        return gem;
    }

    // Daten eines gesockelten legendaeren Juwels, wie im Spiel gemessen (Ymir's Blood, 07.12.2026).
    static Dictionary<string, string> Legendary()
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        d["pt.loot"] = "unique.stat=-0.7956@ResistancePct|Flat|Elemental;sfu.res-cap-highest=4";
        d["pt.ilvl"] = "100";
        d["pt.born"] = "1";
        d["pt.unique.rules"] = "r7";
        d["pt.jewel.balance532"] = "1";
        return d;
    }

    static Dictionary<string, string> Common()
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        d["pt.loot"] = "life=12@Life|Flat;armor=3@Armor|Flat;fire=0.04@ResistancePct|Flat|Fire";
        d["pt.ilvl"] = "37";
        d["pt.born"] = "1";
        d["pt.rarity"] = "Rare";
        return d;
    }

    static Dictionary<string, string> Cluster()
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        d["pt.loot"] = "sfc.small=1@Cluster|Flat";
        d["sfc.base"] = "large-axe";
        d["sfc.nodes"] = "n1,n2,n3;s1";
        d["sfc.seed"] = "918273645";
        d["pt.ilvl"] = "62";
        d["pt.born"] = "1";
        return d;
    }

    static ItemDrop.ItemData Give(object gem)
    {
        try { return (ItemDrop.ItemData)give.Invoke(null, new object[] { player, gem }); }
        catch (TargetInvocationException e) { throw e.InnerException; }
    }

    static bool Same(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        if (a == null || b == null || a.Count != b.Count) return false;
        foreach (KeyValuePair<string, string> kv in a)
        {
            string v;
            if (!b.TryGetValue(kv.Key, out v) || v != kv.Value) return false;
        }
        return true;
    }

    static string Show(Dictionary<string, string> d)
    {
        if (d == null) return "null";
        List<string> keys = new List<string>(d.Keys); keys.Sort(StringComparer.Ordinal);
        List<string> parts = new List<string>();
        foreach (string k in keys) parts.Add(k + "=" + d[k]);
        return "{" + string.Join(", ", parts.ToArray()) + "}";
    }

    static Vector2i alonePos;

    // Was PoV allein (ohne Pockets, ohne Korrektur) aus dem Juwel macht: das Soll fuer jede Kopie.
    static Dictionary<string, string> PovAlone(string kindId, Dictionary<string, string> data)
    {
        Teardown(); ResetWorld();
        storeOn = false;
        ItemDrop.ItemData it = Give(Gem(kindId, data));
        if (it == null || !inv.ContainsItem(it)) throw new Exception("PovAlone: Juwel nicht im Inventar");
        Dictionary<string, string> soll = new Dictionary<string, string>(it.m_customData);
        alonePos = it.m_gridPos;
        Teardown(); ResetWorld();
        return soll;
    }

    // ------------------------------------------------------------------ Bindung

    static void T_00_Fingerabdruck()
    {
        MethodInfo mark = tRefs.GetMethod("Mark", S);
        string g = (string)mark.Invoke(null, new object[] { give });
        string a = (string)mark.Invoke(null, new object[] { tGem.GetMethod("ApplyTo", I) });
        System.Console.WriteLine("    FINGERABDRUCK Give " + g + "  ApplyTo " + a);
        Check(Array.IndexOf((string[])tRefs.GetField("KnownGive").GetValue(null), g) >= 0, "Rumpf von Jewels.Give ist der gepruefte (" + g + ")");
        Check(Array.IndexOf((string[])tRefs.GetField("KnownApplyTo").GetValue(null), a) >= 0, "Rumpf von Gem.ApplyTo ist der gepruefte (" + a + ")");
        Check((string)mark.Invoke(null, new object[] { give }) == g, "Fingerabdruck ist wiederholbar");
        Check((string)mark.Invoke(null, new object[] { addItem }) != g, "ein anderer Rumpf hat einen anderen Fingerabdruck");
    }

    static void T_07_AndererRumpfBleibtAus()
    {
        // Ein PoV-Update aendert Give oder ApplyTo: Resolve muss ablehnen, auch wenn Signaturen und grobe Form noch passen.
        foreach (string field in new[] { "KnownGive", "KnownApplyTo" })
        {
            string[] known = (string[])tRefs.GetField(field).GetValue(null);
            string keep = known[0];
            known[0] = "0000000000000000";
            try
            {
                List<string> missing = new List<string>();
                object r = ResolveRefs(pov, missing);
                Check(r == null && missing.Count == 1 && missing[0].Contains("anderen Rumpf"), field + " passt nicht: Resolve liefert null (" + string.Join("; ", missing.ToArray()) + ")");
            }
            finally { known[0] = keep; }
        }
        Check(ResolveRefs(pov, new List<string>()) != null, "danach passt es wieder");
    }

    static void T_01_RefsResolve()
    {
        List<string> missing = new List<string>();
        object r = ResolveRefs(pov, missing);
        Check(r != null, "Refs.Resolve findet alle Stellen in PoV " + pov.GetName().Version + (missing.Count > 0 ? ": " + string.Join("; ", missing.ToArray()) : ""));
        if (r == null) return;
        Check((MethodInfo)tRefs.GetField("Give").GetValue(r) == give, "Give ist PassiveTree.Jewels.Give(Player, Gem)");
        MethodInfo byNameRef = (MethodInfo)tRefs.GetField("AddItemByName").GetValue(r);
        Check(byNameRef != null && byNameRef.GetParameters()[0].ParameterType == typeof(string), "Give ruft Inventory.AddItem(Name, ...) auf: " + byNameRef);
        Check((MethodInfo)tRefs.GetField("AddItem").GetValue(r) == addItem, "AddItem ist Inventory.AddItem(ItemData)");
        Check((string)tRefs.GetMethod("KindIdOf").Invoke(r, new object[] { Gem("YmirsBlood", null) }) == "YmirsBlood", "KindIdOf liest Gem.Kind.Id");
    }

    static void T_02_RefsResolveFremdesAssembly()
    {
        List<string> missing = new List<string>();
        object r = ResolveRefs(our, missing);
        Check(r == null && missing.Count > 0, "fremdes Assembly: Resolve liefert null und nennt die fehlenden Stellen (" + string.Join("; ", missing.ToArray()) + ")");
        missing.Clear();
        Check(ResolveRefs(null, missing) == null && missing.Count > 0, "kein Assembly: Resolve liefert null");
    }

    static void T_03_PocketsEchtePatchKlasse()
    {
        // Die echte Patch-Klasse von PoV Pockets 1.1.0 einhaengen (nicht ausfuehren): Ziel und Prioritaet wie erwartet?
        Type patch = pockets.GetType("PoVPockets.AutoStore+AddItemPatch", true);
        hPockets = new Harmony(PocketsId);
        hPockets.CreateClassProcessor(patch).Patch();
        Patch theirs = (Patch)tFix.GetMethod("PrefixOf").Invoke(null, new object[] { addItem, PocketsId });
        Check(theirs != null, "PoV Pockets' AutoStore+AddItemPatch haengt als Prefix an Inventory.AddItem(ItemData)");
        if (theirs == null) return;
        Check(theirs.priority == 600, "seine Prioritaet ist 600 (ist " + theirs.priority + ")");
        Check(theirs.PatchMethod.DeclaringType == patch, "der Prefix ist AutoStore+AddItemPatch.Prefix");
        string why;
        Check(InstallFix(out why), "Install gegen die echte Patch-Klasse gelingt" + (why != null ? ": " + why : ""));
        Check((bool)tFix.GetMethod("RunsBefore").Invoke(null, new object[] { addItem, OurId, PocketsId }), "unser Prefix laeuft vor dem von PoV Pockets");
        string order = (string)tFix.GetMethod("PrefixOrder").Invoke(null, new object[] { addItem });
        Check(order.StartsWith(OurId + " (800)") && order.Contains(PocketsId + " (600)"), "Reihenfolge: " + order);
        Patches g = Harmony.GetPatchInfo(give);
        Check(g != null && g.Prefixes.Count == 1 && g.Finalizers.Count == 1, "Jewels.Give traegt genau einen Prefix und einen Finalizer von uns");
    }

    static void T_04_OhnePocketsKeinPatch()
    {
        string why;
        bool ok = InstallFix(out why);
        Check(!ok && why != null, "ohne Prefix von PoV Pockets: Install lehnt ab (" + why + ")");
        Patches g = Harmony.GetPatchInfo(give);
        Check(g == null || (g.Prefixes.Count == 0 && g.Finalizers.Count == 0), "Jewels.Give bleibt ungepatcht");
        Patches a = Harmony.GetPatchInfo(addItem);
        Check(a == null || a.Prefixes.Count == 0, "Inventory.AddItem(ItemData) bleibt ungepatcht");
        Check(!(bool)tFix.GetProperty("Active").GetValue(null, null), "Fix.Active == false");
    }

    static void T_05_PocketsPrioritaetZuHoch()
    {
        InstallPocketsStandIn(900);
        string why;
        bool ok = InstallFix(out why);
        Check(!ok && why != null, "Pockets-Prefix mit Prioritaet 900: Install lehnt ab (" + why + ")");
        Patches g = Harmony.GetPatchInfo(give);
        Check(g == null || (g.Prefixes.Count == 0 && g.Finalizers.Count == 0), "Jewels.Give bleibt ungepatcht");
        Patch ours = (Patch)tFix.GetMethod("PrefixOf").Invoke(null, new object[] { addItem, OurId });
        Check(ours == null, "kein Prefix von uns an Inventory.AddItem(ItemData)");
    }

    static void T_06_GleichePrioritaetBeforeEntscheidet()
    {
        InstallPocketsStandIn(800);
        InstallFix();
        ItemDrop.ItemData r = Give(Gem("YmirsBlood", Legendary()));
        Check(pocket.GetAllItems().Count == 1 && Same(pocket.GetAllItems()[0].m_customData, r.m_customData),
              "Pockets-Prefix mit Prioritaet 800: unser Prefix laeuft trotzdem zuerst (before), Kopie traegt die Daten");
    }

    // ------------------------------------------------------------------ Verhalten

    static void T_10_FehlerOhneKorrektur()
    {
        InstallPocketsStandIn(600);
        Dictionary<string, string> d = Legendary();
        ItemDrop.ItemData r = Give(Gem("YmirsBlood", d));
        Check(r != null && !inv.ContainsItem(r), "PoVs Rueckgabe-Objekt liegt nicht im Inventar (wie im Spiel gemessen)");
        Check(inv.GetAllItems().Count == 0 && pocket.GetAllItems().Count == 1, "das Juwel liegt als Kopie in der Tasche");
        Dictionary<string, string> got = pocket.GetAllItems()[0].m_customData;
        System.Console.WriteLine("    Sockel : " + Show(d));
        System.Console.WriteLine("    Tasche : " + Show(got));
        Check(got["pt.loot"] != d["pt.loot"], "ohne Korrektur: pt.loot in der Tasche ist ein anderer Wurf");
        Check(!got.ContainsKey("pt.ilvl") && !got.ContainsKey("pt.born"), "ohne Korrektur: pt.ilvl und pt.born fehlen in der Tasche");
        Check(infos.Count == 0 && warns.Count == 0, "keine Logzeile (Plugin nicht eingehaengt)");
    }

    static void RunFixed(string kindId, Dictionary<string, string> data, string label)
    {
        Dictionary<string, string> soll = PovAlone(kindId, data);
        InstallPocketsStandIn(600);
        InstallFix();
        ItemDrop.ItemData r = Give(Gem(kindId, data));
        Check(inv.GetAllItems().Count == 0 && pocket.GetAllItems().Count == 1, label + ": das Juwel liegt weiter in der Tasche (Verhalten von Pockets unveraendert)");
        Dictionary<string, string> got = pocket.GetAllItems()[0].m_customData;
        Check(Same(got, soll), label + ": Kopie in der Tasche == was PoV allein schreibt. Tasche " + Show(got) + (Same(got, soll) ? "" : " Soll " + Show(soll)));
        if (data != null) foreach (KeyValuePair<string, string> kv in data)
            Check(got.ContainsKey(kv.Key) && got[kv.Key] == kv.Value, label + ": " + kv.Key + " behalten");
        Check(r != null && Same(r.m_customData, soll), label + ": PoVs Rueckgabe-Objekt traegt dieselben Daten");
        Check(!ReferenceEquals(got, r.m_customData), label + ": Kopie hat ein eigenes Daten-Objekt");
        Check(infos.Count == 1 && infos[0].StartsWith("Jewels.Give " + kindId + ": Daten vor dem Einlagern geschrieben") && infos[0].Contains("eingelagert"),
              label + ": genau eine Diagnosezeile (" + (infos.Count > 0 ? infos[0] : "keine") + ")");
        Check(warns.Count == 0, label + ": keine Warnung");
        Check(Counter("Gives") == 1 && Counter("Applied") == 1 && Counter("InPocket") == 1 && Counter("InInventory") == 0 && Counter("NotTaken") == 0, label + ": Zaehler 1/1/1/0/0");
    }

    static void T_11_Legendaer() { RunFixed("YmirsBlood", Legendary(), "legendaeres Juwel"); }
    static void T_12_Gewoehnlich() { RunFixed("PT_JewelCrimson", Common(), "gewoehnliches Juwel"); }
    static void T_13_Cluster() { RunFixed("PT_ClusterLarge", Cluster(), "Cluster-Juwel"); }
    static void T_14_OhneDaten()
    {
        // Juwel ohne gespeicherte Daten (kommt nicht aus einem Sockel): das Plugin fasst es nicht an, altes Verhalten.
        InstallPocketsStandIn(600);
        InstallFix();
        ItemDrop.ItemData r = Give(Gem("PT_JewelBlank", null));
        Check(pocket.GetAllItems().Count == 1 && inv.GetAllItems().Count == 0, "Juwel ohne Daten: liegt wie bisher in der Tasche");
        Dictionary<string, string> got = pocket.GetAllItems()[0].m_customData;
        Check(got.ContainsKey("pt.unique.rules") && got["pt.unique.rules"].StartsWith("fresh") && !got.ContainsKey("pt.born"), "Juwel ohne Daten: Kopie ist der frische Gegenstand, unveraendert " + Show(got));
        Check(r != null && r.m_customData.ContainsKey("pt.born"), "Juwel ohne Daten: PoV hat sein eigenes ApplyTo wie bisher auf dem Rueckgabe-Objekt ausgefuehrt");
        Check(infos.Count == 1 && infos[0].Contains("ohne gespeicherte Daten") && warns.Count == 0, "Juwel ohne Daten: eine Diagnosezeile (" + (infos.Count > 0 ? infos[0] : "keine") + ")");
        Check(Counter("NoData") == 1 && Counter("Gives") == 0 && Counter("Applied") == 0, "Juwel ohne Daten: Zaehler NoData 1, Applied 0");
        AssertIdle("nach Juwel ohne Daten");
    }

    static void T_15_EinlagernAus()
    {
        Dictionary<string, string> soll = PovAlone("YmirsBlood", Legendary());
        InstallPocketsStandIn(600);
        InstallFix();
        storeOn = false;
        ItemDrop.ItemData r = Give(Gem("YmirsBlood", Legendary()));
        Check(r != null && inv.ContainsItem(r) && pocket.GetAllItems().Count == 0, "Einlagern aus: das Original liegt im Inventar");
        Check(Same(r.m_customData, soll), "Einlagern aus: Daten wie ohne Plugin " + Show(r.m_customData));
        Check(r.m_gridPos.x == alonePos.x && r.m_gridPos.y == alonePos.y && inv.GetAllItems().Count == 1, "Einlagern aus: gleicher Platz wie ohne Plugin (" + r.m_gridPos.x + "," + r.m_gridPos.y + "), ein Gegenstand");
        Check(infos.Count == 1 && infos[0].Contains("es liegt im Inventar"), "Einlagern aus: Diagnosezeile nennt das Inventar (" + (infos.Count > 0 ? infos[0] : "keine") + ")");
        Check(Counter("InInventory") == 1 && Counter("InPocket") == 0, "Einlagern aus: Zaehler InInventory 1");
    }

    static void T_16_SchalterAus()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        fixEnabled = false;
        Dictionary<string, string> d = Legendary();
        Give(Gem("YmirsBlood", d));
        Dictionary<string, string> got = pocket.GetAllItems()[0].m_customData;
        Check(got["pt.loot"] != d["pt.loot"] && !got.ContainsKey("pt.ilvl"), "Schalter aus: altes Verhalten (Gegenprobe), Kopie ist der frische Wurf");
        Check(infos.Count == 0 && warns.Count == 0 && Counter("Gives") == 0, "Schalter aus: keine Logzeile, Zaehler 0");
        fixEnabled = true;
        ItemDrop.ItemData r = Give(Gem("YmirsBlood", d));
        Check(pocket.GetAllItems().Count == 2 && Same(pocket.GetAllItems()[1].m_customData, r.m_customData) && pocket.GetAllItems()[1].m_customData["pt.loot"] == d["pt.loot"],
              "Schalter wieder an: naechstes Juwel kommt richtig an");
    }

    static void T_17_InventarVoll()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        for (int i = 0; i < 32; i++) { ItemDrop.ItemData f = Fresh("Stone" + i); inv.GetAllItems().Add(f); f.m_gridPos = new Vector2i(i % 8, i / 8); }
        fresh.Clear();
        ItemDrop.ItemData r = Give(Gem("YmirsBlood", Legendary()));
        Check(r == null, "Inventar voll: Give liefert null (PoV legt selbst ab, hier ohne Unity nichts)");
        Check(fresh.Count == 0 && pocket.GetAllItems().Count == 0 && inv.GetAllItems().Count == 32, "Inventar voll: nichts erzeugt, nichts eingelagert, nichts verdraengt");
        Check(infos.Count == 1 && infos[0].Contains("kein freier Platz"), "Inventar voll: Diagnosezeile (" + (infos.Count > 0 ? infos[0] : "keine") + ")");
        Check(Counter("NotTaken") == 1 && Counter("Applied") == 0, "Inventar voll: Zaehler NotTaken 1, Applied 0");
        AssertIdle("nach vollem Inventar");
    }

    // Nach jedem Give muss der Zustand leer sein: ein gleichnamiger Gegenstand ausserhalb von Give bleibt unberuehrt.
    static void AssertIdle(string label)
    {
        ItemDrop.ItemData probe = Fresh("YmirsBlood");
        Dictionary<string, string> before = new Dictionary<string, string>(probe.m_customData);
        otherInv.AddItem(probe);
        Check(Same(probe.m_customData, before), label + ": AddItem ausserhalb von Give laesst einen gleichnamigen Gegenstand unberuehrt (fremdes Inventar)");
        if (inv.GetEmptySlots() > 0)
        {
            bool keep = storeOn; storeOn = false;
            ItemDrop.ItemData p2 = Fresh("YmirsBlood");
            Dictionary<string, string> b2 = new Dictionary<string, string>(p2.m_customData);
            inv.AddItem(p2);
            Check(Same(p2.m_customData, b2), label + ": ebenso im Spieler-Inventar");
            inv.RemoveItem(p2);
            storeOn = keep;
        }
    }

    static void T_18_AusserhalbVonGive()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        AssertIdle("vor dem ersten Give");
        Give(Gem("YmirsBlood", Legendary()));
        AssertIdle("nach einem Give");
        Check(Counter("Gives") == 1 && infos.Count == 1, "nur das eine Give zaehlt");
    }

    static void T_19_AndererGegenstandWaehrendGive()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        ItemDrop.ItemData stranger = null, sameNameElsewhere = null;
        Dictionary<string, string> strangerBefore = null, elsewhereBefore = null;
        byName = delegate(Inventory target, string name)
        {
            // Ein anderer Mod legt waehrend Give etwas anderes ins Spieler-Inventar und ein gleichnamiges Juwel in eine Kiste.
            stranger = Fresh("Wood"); strangerBefore = new Dictionary<string, string>(stranger.m_customData);
            bool keep = storeOn; storeOn = false; target.AddItem(stranger); storeOn = keep;
            sameNameElsewhere = Fresh(name); elsewhereBefore = new Dictionary<string, string>(sameNameElsewhere.m_customData);
            otherInv.AddItem(sameNameElsewhere);
            return VanillaByName(target, name);
        };
        Dictionary<string, string> d = Legendary();
        Give(Gem("YmirsBlood", d));
        Check(Same(stranger.m_customData, strangerBefore), "fremder Gegenstand im Spieler-Inventar waehrend Give bleibt unberuehrt");
        Check(Same(sameNameElsewhere.m_customData, elsewhereBefore), "gleichnamiges Juwel in einem anderen Inventar bleibt unberuehrt");
        Check(pocket.GetAllItems().Count == 1 && pocket.GetAllItems()[0].m_customData["pt.loot"] == d["pt.loot"], "das Juwel selbst kommt richtig in die Tasche");
        Check(Counter("Applied") == 1, "Daten genau einmal frueh geschrieben");
    }

    static void T_20_AusnahmeInGive()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        byName = delegate(Inventory target, string name) { throw new InvalidOperationException("Testausnahme"); };
        Exception seen = null;
        try { Give(Gem("YmirsBlood", Legendary())); } catch (Exception e) { seen = e; }
        Check(seen is InvalidOperationException && seen.Message == "Testausnahme", "Ausnahme aus Give kommt unveraendert beim Aufrufer an (" + (seen == null ? "keine" : seen.GetType().Name) + ")");
        Check(infos.Count == 1 && infos[0].Contains("Ausnahme in PoV"), "Diagnosezeile nennt die Ausnahme");
        byName = VanillaByName;
        AssertIdle("nach einer Ausnahme");
        infos.Clear();
        Dictionary<string, string> d = Legendary();
        Give(Gem("YmirsBlood", d));
        Check(pocket.GetAllItems().Count == 1 && pocket.GetAllItems()[0].m_customData["pt.loot"] == d["pt.loot"], "das naechste Give arbeitet wieder richtig");
    }

    static void T_21_AusnahmeNachDemEinlagern()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        byName = delegate(Inventory target, string name) { VanillaByName(target, name); throw new InvalidOperationException("spaet"); };
        Exception seen = null;
        try { Give(Gem("YmirsBlood", Legendary())); } catch (Exception e) { seen = e; }
        Check(seen is InvalidOperationException, "spaete Ausnahme kommt an");
        Check(pocket.GetAllItems().Count == 1 && pocket.GetAllItems()[0].m_customData.ContainsKey("pt.ilvl"), "die schon eingelagerte Kopie traegt die Daten");
        byName = VanillaByName;
        AssertIdle("nach spaeter Ausnahme");
    }

    static void T_22_Verschachtelt()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        bool inner = false;
        ItemDrop.ItemData innerResult = null;
        byName = delegate(Inventory target, string name)
        {
            if (!inner) { inner = true; innerResult = Give(Gem("PT_JewelCrimson", Common())); }
            return VanillaByName(target, name);
        };
        Give(Gem("YmirsBlood", Legendary()));
        Check(warns.Count == 1 && warns[0].Contains("verschachtelt"), "verschachteltes Give: eine Warnung, keine Korrektur fuer diesen Aufruf");
        Check(Counter("Applied") == 0, "verschachtelt: nichts frueh geschrieben (altes Verhalten, keine falschen Daten)");
        foreach (ItemDrop.ItemData it in pocket.GetAllItems())
            Check(it.m_customData.ContainsKey("pt.unique.rules") && it.m_customData["pt.unique.rules"].StartsWith("fresh"), "verschachtelt: Kopie ist der frische Wurf, nicht das Juwel des anderen Aufrufs");
        byName = VanillaByName; warns.Clear(); infos.Clear();
        AssertIdle("nach verschachteltem Give");
        Dictionary<string, string> d = Legendary();
        Give(Gem("YmirsBlood", d));
        Check(pocket.GetAllItems()[pocket.GetAllItems().Count - 1].m_customData["pt.loot"] == d["pt.loot"], "danach arbeitet die Korrektur wieder");
    }

    static void T_23_ZweiJuwelenNacheinander()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        Dictionary<string, string> a = Legendary(), b = Common(), c = Cluster();
        Give(Gem("YmirsBlood", a)); Give(Gem("PT_JewelCrimson", b)); Give(Gem("PT_ClusterLarge", c));
        List<ItemDrop.ItemData> p = pocket.GetAllItems();
        Check(p.Count == 3 && p[0].m_customData["pt.loot"] == a["pt.loot"] && p[1].m_customData["pt.loot"] == b["pt.loot"] && p[2].m_customData["sfc.seed"] == c["sfc.seed"],
              "drei Juwelen nacheinander: jede Kopie traegt ihre eigenen Daten");
        Check(infos.Count == 3 && Counter("Applied") == 3 && Counter("InPocket") == 3, "drei Diagnosezeilen, Zaehler 3");
    }

    static void T_24_SpielerOderJuwelNull()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        ItemDrop.ItemData r1 = (ItemDrop.ItemData)give.Invoke(null, new object[] { null, Gem("YmirsBlood", Legendary()) });
        ItemDrop.ItemData r2 = (ItemDrop.ItemData)give.Invoke(null, new object[] { player, null });
        Check(r1 == null && r2 == null, "Give(null, Juwel) und Give(Spieler, null) liefern null wie bisher");
        Check(infos.Count == 0 && warns.Count == 0 && Counter("Gives") == 0, "dabei keine Logzeile, kein Zaehler");
        AssertIdle("nach Give mit null");
    }

    static void T_25_Deinstallieren()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        tFix.GetMethod("Uninstall").Invoke(null, new object[] { hFix }); hFix = null;
        Patches g = Harmony.GetPatchInfo(give);
        Check(g == null || (g.Prefixes.Count == 0 && g.Finalizers.Count == 0), "nach Uninstall: Jewels.Give ohne unsere Patches");
        Check(tFix.GetMethod("PrefixOf").Invoke(null, new object[] { addItem, OurId }) == null, "nach Uninstall: kein Prefix von uns an Inventory.AddItem(ItemData)");
        Dictionary<string, string> d = Legendary();
        Give(Gem("YmirsBlood", d));
        Check(pocket.GetAllItems()[0].m_customData["pt.loot"] != d["pt.loot"], "nach Uninstall: altes Verhalten");
    }

    // Wie AdventureBackpacks' InventoryPatches+AddItemPatch (Prioritaet 800, bool): nimmt denselben Gegenstand (keine Kopie)
    // in ein anderes Inventar und ueberspringt das Original. Zuerst eingehaengt, laeuft also vor unserem Prefix.
    static Inventory backpack;
    static bool BackpackStandIn(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
    {
        if (backpack == null || item == null || !ReferenceEquals(__instance, inv)) return true;
        backpack.GetAllItems().Add(item);
        __result = true;
        return false;
    }

    static void T_26_FremderPrefixMitPrioritaet800()
    {
        backpack = new Inventory("Backpack", null, 4, 2);
        try
        {
            HarmonyMethod hm = new HarmonyMethod(typeof(PocketsJewelFixTest).GetMethod("BackpackStandIn", S));
            hm.priority = 800;
            hWorld.Patch(addItem, prefix: hm);
            InstallPocketsStandIn(600);
            InstallFix();
            string order = (string)tFix.GetMethod("PrefixOrder").Invoke(null, new object[] { addItem });
            System.Console.WriteLine("    Reihenfolge: " + order);
            Dictionary<string, string> d = Legendary();
            ItemDrop.ItemData r = Give(Gem("YmirsBlood", d));
            Check(backpack.GetAllItems().Count == 1 && ReferenceEquals(backpack.GetAllItems()[0], r), "fremder Prefix (800) nimmt denselben Gegenstand: er liegt einmal im Rucksack");
            Check(pocket.GetAllItems().Count == 0 && inv.GetAllItems().Count == 0, "keine zweite Kopie in Tasche oder Inventar");
            Check(r.m_customData["pt.loot"] == d["pt.loot"] && r.m_customData["pt.ilvl"] == "100" && r.m_customData["pt.born"] == "1", "der Gegenstand im Rucksack traegt die Daten des Juwels");
            Check(warns.Count == 0 && infos.Count == 1, "eine Diagnosezeile, keine Warnung (" + (infos.Count > 0 ? infos[0] : "keine") + ")");
            AssertIdleSkippingBackpack();
        }
        finally { backpack = null; }
    }

    static void AssertIdleSkippingBackpack()
    {
        Inventory keep = backpack; backpack = null;
        try { AssertIdle("nach fremdem Prefix"); } finally { backpack = keep; }
    }

    // Ein anderer Mod legt in seinem eigenen Prefix an Jewels.Give ein gleichnamiges Juwel ins Spieler-Inventar.
    static ItemDrop.ItemData foreign;
    static Dictionary<string, string> foreignBefore;
    static void ForeignGivePrefix()
    {
        bool keep = storeOn; storeOn = false;
        foreign = Fresh("YmirsBlood");
        foreign.m_customData["pt.loot"] = "fremdes Juwel";
        foreignBefore = new Dictionary<string, string>(foreign.m_customData);
        inv.AddItem(foreign);
        storeOn = keep;
    }

    static void T_27_GleichnamigesJuwelAusFremdemGivePrefix()
    {
        InstallPocketsStandIn(600);
        InstallFix();
        hWorld.Patch(give, prefix: new HarmonyMethod(typeof(PocketsJewelFixTest).GetMethod("ForeignGivePrefix", S)));
        Dictionary<string, string> d = Legendary();
        Give(Gem("YmirsBlood", d));
        Check(foreign != null && inv.ContainsItem(foreign) && Same(foreign.m_customData, foreignBefore), "gleichnamiges Juwel aus einem fremden Give-Prefix bleibt unberuehrt (wir schalten erst danach scharf)");
        Check(pocket.GetAllItems().Count == 1 && pocket.GetAllItems()[0].m_customData["pt.loot"] == d["pt.loot"], "das zurueckgelegte Juwel kommt richtig in die Tasche");
        Check(Counter("Applied") == 1 && warns.Count == 0, "genau einmal frueh geschrieben, keine Warnung");
    }
}
