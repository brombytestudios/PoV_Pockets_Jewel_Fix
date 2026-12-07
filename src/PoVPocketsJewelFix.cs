// PoV Pockets Jewel Fix: Juwelen behalten ihre Daten (Wuerfe, pt.ilvl, pt.born), wenn Path of Valheiman sie ueber
// Jewels.Give zuruecklegt und PoV Pockets sie automatisch in eine Tasche raeumt.
//
// Ursache (IL von PoV 7.2.1, Valheim, PoV Pockets 1.1.0; Docs\PoV-Pockets-Juwel-Korrektur.md):
//   Jewels.Give ruft Inventory.AddItem(Name, ...) und schreibt die Daten des Juwels erst danach (Gem.ApplyTo) auf den
//   zurueckgegebenen Gegenstand. Valheim erzeugt in AddItem(Name, ...) einen frischen Gegenstand (PoV wuerfelt ihn schon in
//   ItemDrop.Awake) und reicht ihn an Inventory.AddItem(ItemData). Dort lagert PoV Pockets (Prefix, Prioritaet 600) eine
//   Kopie in die Tasche und ueberspringt das Original. PoV schreibt die echten Daten danach auf einen Gegenstand, der
//   nirgends liegt; in der Tasche bleibt der frische Wurf. Auch PoVs Postfixe an AddItem(Name, ...) (LootAffixes/OnCreate,
//   Identify/OnCreate: setzt pt.born) laufen nur noch auf diesem Gegenstand; darum fehlt der Kopie pt.born.
//
// Korrektur: Solange Jewels.Give laeuft, schreibt ein Prefix auf Inventory.AddItem(ItemData), das vor PoV Pockets laeuft,
//   die Daten des Juwels mit PoVs eigenem Gem.ApplyTo schon auf den frischen Gegenstand. Pockets kopiert dann das richtige
//   Juwel. PoV und Pockets bleiben unveraendert; das Juwel landet weiter dort, wo es ohne dieses Plugin landet. PoVs
//   zweites ApplyTo danach schreibt dieselben Daten noch einmal.
//
// Passt eine Stelle nicht (PoV oder Pockets fehlt, andere Signatur, anderer Aufbau von Give), bleibt das Plugin aus und
// schreibt eine Logzeile. PoV wird nur per Reflection angesprochen, PoV Pockets gar nicht (nur ueber Harmonys Patch-Liste).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace Senfdeckel.PoVPocketsJewelFix
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(PovGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(PocketsGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class PoVPocketsJewelFixPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "senfdeckel.povpocketsjewelfix";
        public const string PluginName = "PoV Pockets Jewel Fix";
        public const string PluginVersion = "1.0.0";
        public const string PovGuid = "treextr.pathofvalheiman";
        public const string PocketsGuid = "local.PoVPockets";       // zugleich die Harmony-Id von PoV Pockets
        public const string TestedPov = "7.2.1";
        public const string TestedPockets = "1.1.0";

        public static ConfigEntry<bool> Enabled;
        static ManualLogSource log;
        Harmony harmony;

        void Awake()
        {
            log = Logger;
            Enabled = Config.Bind("General", "Enabled", true,
                "Jewels keep their rolls and data when Path of Valheiman returns them to the bag and PoV Pockets auto-stores them. " +
                "Turn off to get the unpatched behaviour back.");
            Fix.Info = delegate(string s) { log.LogInfo(s); };
            Fix.Warn = delegate(string s) { log.LogWarning(s); };
            Fix.IsEnabled = delegate { return Enabled.Value; };

            PluginInfo pov, pockets;
            if (!Chainloader.PluginInfos.TryGetValue(PovGuid, out pov) || pov == null || pov.Instance == null)
            {
                log.LogInfo("Path of Valheiman ist nicht geladen: " + PluginName + " bleibt aus.");
                return;
            }
            if (!Chainloader.PluginInfos.TryGetValue(PocketsGuid, out pockets) || pockets == null || pockets.Instance == null)
            {
                log.LogInfo("PoV Pockets ist nicht geladen: " + PluginName + " bleibt aus (ohne PoV Pockets gibt es den Fehler nicht).");
                return;
            }
            string povVersion = pov.Metadata.Version.ToString();
            string pocketsVersion = pockets.Metadata.Version.ToString();

            List<string> missing = new List<string>();
            Refs refs = null;
            try { refs = Refs.Resolve(pov.Instance.GetType().Assembly, missing); }
            catch (Exception e) { missing.Add("Ausnahme: " + e.GetType().Name + ": " + e.Message); }
            if (refs == null)
            {
                log.LogWarning("Path of Valheiman " + povVersion + ": erwartete Stellen fehlen oder sind anders, " + PluginName +
                               " bleibt aus: " + string.Join("; ", missing.ToArray()));
                return;
            }

            harmony = new Harmony(PluginGuid);
            string why;
            if (!Fix.Install(harmony, refs, PocketsGuid, out why))
            {
                log.LogWarning("PoV Pockets " + pocketsVersion + ": " + why + " " + PluginName + " bleibt aus.");
                return;
            }
            log.LogInfo(PluginName + " " + PluginVersion + " aktiv (Path of Valheiman " + povVersion + ", PoV Pockets " + pocketsVersion +
                        "; geprueft mit " + TestedPov + " und " + TestedPockets + "). Prefixe an Inventory.AddItem(ItemData): " +
                        Fix.PrefixOrder(refs.AddItem));
        }

        void OnDestroy()
        {
            if (harmony != null) { Fix.Uninstall(harmony); harmony = null; }
        }
    }

    // Alle Stellen in Path of Valheiman und Valheim, an denen das Plugin haengt. Resolve liefert null, wenn eine fehlt.
    public sealed class Refs
    {
        public MethodInfo Give;        // static ItemDrop.ItemData PassiveTree.Jewels.Give(Player, Jewels.Gem)
        public MethodInfo ApplyTo;     // void Jewels.Gem.ApplyTo(ItemDrop.ItemData)
        public FieldInfo GemKind;      // Jewels.Kind Jewels.Gem.Kind
        public FieldInfo KindId;       // string Jewels.Kind.Id (zugleich der Prefab-Name, den Give an AddItem gibt)
        public MethodInfo AddItem;     // bool Inventory.AddItem(ItemDrop.ItemData)
        public MethodInfo AddItemByName; // ItemDrop.ItemData Inventory.AddItem(string, ...) wie Give es aufruft
        public FieldInfo GemData;      // string Jewels.Gem.Data (gepackte Daten; leer = Juwel ohne gespeicherte Daten)
        public string GiveMark, ApplyMark; // Fingerabdruck der Anweisungen von Give und ApplyTo

        // Fingerabdruecke, mit denen die Korrektur geprueft ist (Give, ApplyTo). PoV 7.0.2 und 7.2.1 haben dieselben.
        // Ein anderer Rumpf heisst: PoV hat den Ablauf geaendert, die Korrektur bleibt aus, bis sie neu geprueft ist.
        public static readonly string[] KnownGive = new string[] { "7c857f77128abf20" };
        public static readonly string[] KnownApplyTo = new string[] { "bc837fcfcd3d9176" };

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        public static Refs Resolve(Assembly pov, List<string> missing)
        {
            Refs r = new Refs();
            if (pov == null) { missing.Add("PoV-Assembly"); return null; }
            Type jewels = pov.GetType("PassiveTree.Jewels", false);
            Type gem = pov.GetType("PassiveTree.Jewels+Gem", false);
            Type kind = pov.GetType("PassiveTree.Jewels+Kind", false);
            if (jewels == null) missing.Add("Typ PassiveTree.Jewels");
            if (gem == null) missing.Add("Typ PassiveTree.Jewels+Gem");
            if (kind == null) missing.Add("Typ PassiveTree.Jewels+Kind");
            if (missing.Count > 0) return null;

            r.Give = jewels.GetMethod("Give", Any, null, new Type[] { typeof(Player), gem }, null);
            if (r.Give == null || !r.Give.IsStatic || r.Give.ReturnType != typeof(ItemDrop.ItemData))
                missing.Add("static ItemData Jewels.Give(Player, Gem)");
            r.ApplyTo = gem.GetMethod("ApplyTo", Any, null, new Type[] { typeof(ItemDrop.ItemData) }, null);
            if (r.ApplyTo == null || r.ApplyTo.IsStatic || r.ApplyTo.ReturnType != typeof(void))
                missing.Add("void Gem.ApplyTo(ItemData)");
            r.GemKind = gem.GetField("Kind", Any);
            if (r.GemKind == null || r.GemKind.IsStatic || r.GemKind.FieldType != kind) missing.Add("Feld Gem.Kind");
            r.GemData = gem.GetField("Data", Any);
            if (r.GemData == null || r.GemData.IsStatic || r.GemData.FieldType != typeof(string)) missing.Add("Feld Gem.Data");
            r.KindId = kind.GetField("Id", Any);
            if (r.KindId == null || r.KindId.IsStatic || r.KindId.FieldType != typeof(string)) missing.Add("Feld Kind.Id");
            r.AddItem = typeof(Inventory).GetMethod("AddItem", Any, null, new Type[] { typeof(ItemDrop.ItemData) }, null);
            if (r.AddItem == null || r.AddItem.IsStatic || r.AddItem.ReturnType != typeof(bool))
                missing.Add("bool Inventory.AddItem(ItemData)");
            if (missing.Count > 0) return null;

            // Aufbau von Give: erst Inventory.AddItem(Name, ...), danach Gem.ApplyTo. Nur dann gibt es den Fehler, und nur
            // dann ist das fruehe ApplyTo dasselbe, was PoV ohnehin gleich danach tut.
            string shape = GiveShape(r);
            if (shape != null) { missing.Add(shape); return null; }
            // Genau: derselbe Rumpf wie geprueft. ApplyTo muss die Daten vollstaendig ersetzen, und Give darf danach nichts
            // mehr auf den Gegenstand schreiben; das sagt nur der ganze Rumpf.
            r.GiveMark = Mark(r.Give);
            r.ApplyMark = Mark(r.ApplyTo);
            if (Array.IndexOf(KnownGive, r.GiveMark) < 0) missing.Add("Jewels.Give hat einen anderen Rumpf als geprueft (Fingerabdruck " + r.GiveMark + ")");
            if (Array.IndexOf(KnownApplyTo, r.ApplyMark) < 0) missing.Add("Gem.ApplyTo hat einen anderen Rumpf als geprueft (Fingerabdruck " + r.ApplyMark + ")");
            if (missing.Count > 0) return null;
            return r;
        }

        static string GiveShape(Refs r)
        {
            int addAt = -1, applyAt = -1, i = 0;
            foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(r.Give))
            {
                MethodInfo m = ins.Value as MethodInfo;
                if (m != null)
                {
                    if (addAt < 0 && m.DeclaringType == typeof(Inventory) && m.Name == "AddItem" && m.ReturnType == typeof(ItemDrop.ItemData))
                    {
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length > 0 && ps[0].ParameterType == typeof(string)) { addAt = i; r.AddItemByName = m; }
                    }
                    else if (addAt >= 0 && applyAt < 0 && m == r.ApplyTo) applyAt = i;
                }
                i++;
            }
            if (addAt < 0) return "Jewels.Give ruft Inventory.AddItem(Name, ...) nicht mehr auf";
            if (applyAt < 0) return "Jewels.Give ruft Gem.ApplyTo nicht mehr nach Inventory.AddItem(Name, ...) auf";
            return null;
        }

        // Fingerabdruck eines Methodenrumpfs: Opcodes und die Namen der angesprochenen Methoden, Felder, Typen und Texte
        // (FNV-1a, 64 Bit). Ohne Token und Sprungziele, damit er nur vom Ablauf abhaengt und nicht vom Rest der DLL.
        public static string Mark(MethodBase method)
        {
            ulong h = 14695981039346656037UL;
            foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(method))
            {
                string s = ins.Key.Name;
                MethodBase mb = ins.Value as MethodBase;
                FieldInfo f = ins.Value as FieldInfo;
                string text = ins.Value as string;
                Type t = ins.Value as Type;
                if (mb != null) s += " " + (mb.DeclaringType != null ? mb.DeclaringType.Name : "") + "::" + mb.Name + "/" + mb.GetParameters().Length;
                else if (f != null) s += " " + (f.DeclaringType != null ? f.DeclaringType.Name : "") + "::" + f.Name;
                else if (text != null) s += " \"" + text + "\"";
                else if (t != null) s += " " + t.Name;
                s += ";";
                for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 1099511628211UL; }
            }
            return h.ToString("x16");
        }

        public bool HasData(object gem)
        {
            return !string.IsNullOrEmpty(GemData.GetValue(gem) as string);
        }

        public string KindIdOf(object gem)
        {
            object k = GemKind.GetValue(gem);
            return k == null ? null : KindId.GetValue(k) as string;
        }
    }

    public static class Fix
    {
        // Vom Plugin gesetzt; die Offline-Tests setzen eigene.
        public static Action<string> Info = delegate { };
        public static Action<string> Warn = delegate { };
        public static Func<bool> IsEnabled = delegate { return true; };
        // Prefab-Name eines Gegenstands. Eigene Stelle, weil UnityEngine.Object.name ausserhalb von Unity nicht laeuft.
        public static Func<ItemDrop.ItemData, string> PrefabNameOf = DefaultPrefabNameOf;

        // Zaehler seit dem Start (fuer Logzeile und Sonde).
        public static int Gives;         // Aufrufe von Jewels.Give, bei denen das Plugin scharf war
        public static int Applied;       // Daten frueh geschrieben
        public static int InPocket;      // danach nicht im Inventar (ein anderer Mod hat es eingelagert)
        public static int InInventory;   // danach im Inventar
        public static int NotTaken;      // Give lieferte nichts (PoV legt das Juwel dann selbst ab)
        public static int NoData;        // Juwel ohne gespeicherte Daten: nicht scharf, altes Verhalten

        public static bool Active { get { return refs != null; } }

        static Refs refs;
        static readonly HashSet<string> warned = new HashSet<string>();

        // Zustand des laufenden Jewels.Give. curGem == null heisst: nicht scharf.
        static int depth;
        static object curGem;
        static Inventory curInv;
        static string curKind;
        static ItemDrop.ItemData curItem;   // der Gegenstand, auf den die Daten frueh geschrieben wurden
        static int curKeys;
        static bool curArmed;

        static string DefaultPrefabNameOf(ItemDrop.ItemData item)
        {
            return item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
        }

        // Haengt die Patches ein. false (mit Grund), wenn PoV Pockets nicht mit einem Prefix an Inventory.AddItem(ItemData)
        // haengt oder unser Prefix nicht sicher vor seinem laeuft; dann ist nichts gepatcht.
        public static bool Install(Harmony harmony, Refs r, string pocketsHarmonyId, out string why)
        {
            why = null;
            Patch theirs = PrefixOf(r.AddItem, pocketsHarmonyId);
            if (theirs == null)
            {
                why = "kein Prefix von PoV Pockets an Inventory.AddItem(ItemData) gefunden.";
                return false;
            }
            if (theirs.priority > Priority.First)
            {
                why = "sein Prefix an Inventory.AddItem(ItemData) hat Prioritaet " + theirs.priority + " und liefe vor der Korrektur.";
                return false;
            }
            MethodInfo addPrefix = typeof(Fix).GetMethod("AddItemPrefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo givePrefix = typeof(Fix).GetMethod("GivePrefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo giveFinalizer = typeof(Fix).GetMethod("GiveFinalizer", BindingFlags.Static | BindingFlags.NonPublic);
            refs = r;
            try
            {
                HarmonyMethod first = new HarmonyMethod(addPrefix);
                first.priority = Priority.First;
                first.before = new string[] { pocketsHarmonyId };
                harmony.Patch(r.AddItem, prefix: first);
                // Scharf erst nach allen anderen Prefixen an Give: was ein anderer Mod dort ins Inventar legt, geht uns nichts an.
                HarmonyMethod last = new HarmonyMethod(givePrefix);
                last.priority = Priority.Last;
                harmony.Patch(r.Give, prefix: last, finalizer: new HarmonyMethod(giveFinalizer));
            }
            catch (Exception e)
            {
                Uninstall(harmony);
                why = "Patchen fehlgeschlagen (" + e.GetType().Name + ": " + e.Message + ").";
                return false;
            }
            if (!RunsBefore(r.AddItem, harmony.Id, pocketsHarmonyId))
            {
                Uninstall(harmony);
                why = "die Korrektur liefe an Inventory.AddItem(ItemData) nicht vor seinem Prefix (" + PrefixOrder(r.AddItem) + ").";
                return false;
            }
            return true;
        }

        public static void Uninstall(Harmony harmony)
        {
            refs = null;
            Clear();
            depth = 0;
            try { harmony.UnpatchSelf(); } catch (Exception) { }
        }

        public static Patch PrefixOf(MethodBase method, string owner)
        {
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) return null;
            foreach (Patch p in info.Prefixes) if (p.owner == owner) return p;
            return null;
        }

        // Harmony ordnet Prefixe nach Prioritaet (hoch zuerst); bei Gleichstand entscheidet "before".
        public static bool RunsBefore(MethodBase method, string ours, string theirs)
        {
            Patch a = PrefixOf(method, ours), b = PrefixOf(method, theirs);
            if (a == null || b == null) return false;
            if (a.priority != b.priority) return a.priority > b.priority;
            return a.before != null && Array.IndexOf(a.before, theirs) >= 0;
        }

        public static string PrefixOrder(MethodBase method)
        {
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) return "keine";
            List<Patch> list = new List<Patch>(info.Prefixes);
            list.Sort(delegate(Patch x, Patch y) { return y.priority != x.priority ? y.priority.CompareTo(x.priority) : x.index.CompareTo(y.index); });
            List<string> names = new List<string>();
            foreach (Patch p in list) names.Add(p.owner + " (" + p.priority + ")");
            return names.Count == 0 ? "keine" : string.Join(", ", names.ToArray());
        }

        static void Clear()
        {
            curGem = null; curInv = null; curKind = null; curItem = null; curKeys = 0; curArmed = false;
        }

        static void WarnOnce(string key, string text)
        {
            if (warned.Add(key)) Warn(text);
        }

        // Jewels.Give(Player p, Gem g): merkt sich Juwel und Inventar fuer die Dauer des Aufrufs.
        static void GivePrefix(Player __0, object __1)
        {
            depth++;
            try
            {
                if (depth > 1)
                {
                    // Give in Give kommt in PoV nicht vor. Falls doch: nichts anfassen, altes Verhalten.
                    Clear();
                    WarnOnce("nested", "Jewels.Give lief verschachtelt: fuer diesen Aufruf keine Korrektur.");
                    return;
                }
                Clear();
                Refs r = refs;
                if (r == null || !IsEnabled() || ReferenceEquals(__0, null) || __1 == null) return;
                Inventory inv = __0.GetInventory();
                string kind = r.KindIdOf(__1);
                if (inv == null || string.IsNullOrEmpty(kind)) return;
                if (!r.HasData(__1))
                {
                    // Ohne gespeicherte Daten laesst PoVs ApplyTo den frischen Gegenstand fast, wie er ist, und setzt pt.born.
                    // Frueh geschrieben wuerde das PoVs Identify.Birth (Postfix nach AddItem) ueberspringen lassen. Solche
                    // Juwelen kommen nicht aus einem Sockel: nichts anfassen.
                    NoData++;
                    Info("Jewels.Give " + kind + ": Juwel ohne gespeicherte Daten, keine Korrektur (PoV erzeugt es frisch, unveraendert).");
                    return;
                }
                curGem = __1; curInv = inv; curKind = kind; curArmed = true;
            }
            catch (Exception e)
            {
                Clear();
                WarnOnce("give-prefix", "Jewels.Give: Vorbereitung fehlgeschlagen (" + e.GetType().Name + ": " + e.Message + "), keine Korrektur.");
            }
        }

        // Inventory.AddItem(ItemData), vor PoV Pockets: schreibt die Daten des Juwels auf den frischen Gegenstand.
        static void AddItemPrefix(Inventory __instance, ItemDrop.ItemData __0)
        {
            object gem = curGem;
            if (gem == null) return;                                  // ausserhalb von Jewels.Give: nichts
            if (curItem != null || __0 == null || !ReferenceEquals(__instance, curInv)) return;
            try
            {
                Refs r = refs;
                if (r == null || __instance.ContainsItem(__0)) return;
                if (PrefabNameOf(__0) != curKind) return;             // nicht das Juwel dieses Aufrufs
                r.ApplyTo.Invoke(gem, new object[] { __0 });
                curItem = __0;
                curKeys = __0.m_customData != null ? __0.m_customData.Count : 0;
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                WarnOnce("apply", "Daten des Juwels " + curKind + " konnten nicht frueh geschrieben werden (" + inner.GetType().Name + ": " +
                                  inner.Message + "); PoV schreibt sie wie bisher danach.");
            }
        }

        // Laeuft immer, auch nach einer Ausnahme in Give: Zustand loeschen, eine Diagnosezeile je Aufruf.
        static void GiveFinalizer(ItemDrop.ItemData __result, Exception __exception)
        {
            if (depth > 0) depth--;
            if (depth > 0) return;
            try
            {
                if (!curArmed) return;
                Gives++;
                string head = "Jewels.Give " + curKind + ": ";
                if (__exception != null)
                {
                    Info(head + "Ausnahme in PoV (" + __exception.GetType().Name + "), Daten frueh geschrieben: " + (curItem != null ? "ja" : "nein") + ".");
                    return;
                }
                if (curItem != null)
                {
                    Applied++;
                    string wrote = "Daten vor dem Einlagern geschrieben (" + curKeys + " Schluessel); ";
                    if (__result == null)
                    {
                        NotTaken++;
                        Info(head + wrote + "Give lieferte danach nichts, PoV legt das Juwel selbst ab (unveraendert).");
                    }
                    else if (curInv.ContainsItem(__result))
                    {
                        InInventory++;
                        Info(head + wrote + "es liegt im Inventar.");
                    }
                    else
                    {
                        InPocket++;
                        Info(head + wrote + "es liegt nicht im Inventar (ein anderer Mod hat es eingelagert); der Gegenstand trug die Daten schon davor.");
                    }
                }
                else if (__result == null)
                {
                    NotTaken++;
                    Info(head + "Give lieferte nichts, ohne dass ein Gegenstand ans Inventar ging (kein freier Platz oder kein Prefab); PoV legt das Juwel selbst ab (unveraendert).");
                }
                else if (curInv.ContainsItem(__result))
                {
                    InInventory++;
                    Info(head + "Daten nicht frueh geschrieben; es liegt im Inventar, PoV hat die Daten wie bisher geschrieben.");
                }
                else
                {
                    Warn(head + "Daten nicht frueh geschrieben und das Juwel liegt nicht im Inventar: eine eingelagerte Kopie kann abweichen.");
                }
            }
            catch (Exception e)
            {
                WarnOnce("give-finalizer", "Jewels.Give: Diagnose fehlgeschlagen (" + e.GetType().Name + ": " + e.Message + ").");
            }
            finally { Clear(); }
        }
    }
}
