<#
.SYNOPSIS
Bindungstest von PoV Pockets Jewel Fix, nur lesend (Mono.Cecil): Gibt es jede Stelle, an der das Plugin haengt, mit der
erwarteten Signatur und dem erwarteten Aufbau?

.DESCRIPTION
- Pflicht (Exit 1 bei Abweichung): PoV 7.2.1, Valheim aus client-pov721, PoV Pockets 1.1.0, unser Plugin aus dist.
- Auskunft: weitere PoV-Staende (6.0.16, 7.0.2, 7.0.3, 7.1.2) und die Server-Assemblies.
- Laedt keine DLL in den Prozess (Cecil liest die Dateien als Bytes), startet nichts.
#>
param([string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path)
$ErrorActionPreference = 'Stop'
$mods = Get-Content (Join-Path $Root 'Tools\mods.json') -Raw | ConvertFrom-Json
$bep = $mods.packages | Where-Object { $_.kind -eq 'bepinex' } | Select-Object -First 1
Add-Type -Path (Join-Path $Root ("downloads\{0}-{1}-{2}\extracted\BepInExPack_Valheim\BepInEx\core\Mono.Cecil.dll" -f $bep.namespace, $bep.name, $bep.version))

function Read-Module([string]$path) { [Mono.Cecil.ModuleDefinition]::ReadModule([System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes($path))) }
function Sig($m) { '{0} {1}({2})' -f $m.ReturnType.Name, $m.Name, ((@($m.Parameters | ForEach-Object { $_.ParameterType.Name })) -join ',') }
$script:n = 0; $script:bad = 0
Add-Type -TypeDefinition 'public static class PjfFnv { public static string H(string s) { ulong h = 14695981039346656037UL; foreach (char c in s) { h ^= c; h *= 1099511628211UL; } return h.ToString("x16"); } }'
function Get-Mark($method) {
  $sb = New-Object System.Text.StringBuilder
  foreach ($ins in $method.Body.Instructions) {
    $s = $ins.OpCode.Name; $o = $ins.Operand
    if ($o -is [Mono.Cecil.MethodReference]) { $s += ' ' + $o.DeclaringType.Name + '::' + $o.Name + '/' + $o.Parameters.Count }
    elseif ($o -is [Mono.Cecil.FieldReference]) { $s += ' ' + $o.DeclaringType.Name + '::' + $o.Name }
    elseif ($o -is [string]) { $s += ' "' + $o + '"' }
    elseif ($o -is [Mono.Cecil.TypeReference]) { $s += ' ' + $o.Name }
    [void]$sb.Append($s + ';')
  }
  [PjfFnv]::H($sb.ToString())
}
# Die im Plugin hinterlegten Fingerabdruecke (Texte im statischen Konstruktor von Refs).
$ourMod = [Mono.Cecil.ModuleDefinition]::ReadModule([System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes((Join-Path $Root 'Tools\PoVPocketsJewelFix\dist\Senfdeckel-PoVPocketsJewelFix\PoVPocketsJewelFix.dll'))))
$known = @(($ourMod.GetType('Senfdeckel.PoVPocketsJewelFix.Refs').Methods | Where-Object { $_.Name -eq '.cctor' }).Body.Instructions |
           Where-Object { $_.Operand -is [string] -and $_.Operand -match '^[0-9a-f]{16}$' } | ForEach-Object { $_.Operand })

function Report([bool]$ok, [bool]$required, [string]$text) {
  $script:n++
  if ($ok) { "  ok    $text" } elseif ($required) { $script:bad++; "  FEHLT $text" } else { "  anders $text (nur Auskunft)" }
}

# ---- Path of Valheiman
$povFiles = [ordered]@{}
foreach ($v in '6.0.16', '7.0.3', '7.1.2', '7.2.1') {
  $f = Get-ChildItem (Join-Path $Root "downloads\treextr-PathOfValheiman-$v") -Recurse -Filter 'PathOfValheiman.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($f) { $povFiles[$v] = $f.FullName }
}
$baur = Join-Path $Root 'server-baur\BepInEx\plugins\treextr-PathOfValheiman\PathOfValheiman\PathOfValheiman.dll'
if (Test-Path $baur) { $povFiles['7.0.2 (server-baur)'] = $baur }
foreach ($k in $povFiles.Keys) {
  $req = ($k -eq '7.2.1')
  $mod = Read-Module $povFiles[$k]
  "PoV $k  $((Get-FileHash $povFiles[$k] -Algorithm SHA256).Hash.Substring(0, 16))  Assembly-Version $($mod.Assembly.Name.Version)"
  $jewels = $mod.GetType('PassiveTree.Jewels')
  $gem = if ($jewels) { $jewels.NestedTypes | Where-Object { $_.Name -eq 'Gem' } }
  $kind = if ($jewels) { $jewels.NestedTypes | Where-Object { $_.Name -eq 'Kind' } }
  Report ([bool]($jewels -and $gem -and $kind)) $req 'Typen PassiveTree.Jewels, Jewels+Gem, Jewels+Kind'
  if (-not ($jewels -and $gem -and $kind)) { continue }
  $give = @($jewels.Methods | Where-Object { $_.Name -eq 'Give' -and $_.IsStatic -and (Sig $_) -eq 'ItemData Give(Player,Gem)' })
  Report ($give.Count -eq 1) $req 'static ItemData Jewels.Give(Player, Gem)'
  $apply = @($gem.Methods | Where-Object { -not $_.IsStatic -and (Sig $_) -eq 'Void ApplyTo(ItemData)' })
  Report ($apply.Count -eq 1) $req 'void Gem.ApplyTo(ItemData)'
  Report ([bool]($gem.Fields | Where-Object { $_.Name -eq 'Kind' -and -not $_.IsStatic -and $_.FieldType.Name -eq 'Kind' })) $req 'Feld Gem.Kind'
  Report ([bool]($kind.Fields | Where-Object { $_.Name -eq 'Id' -and -not $_.IsStatic -and $_.FieldType.FullName -eq 'System.String' })) $req 'Feld Kind.Id (string)'
  if ($give.Count -eq 1) {
    $calls = @($give[0].Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand })
    $addAt = -1; $applyAt = -1; $kindArg = $false
    for ($i = 0; $i -lt $calls.Count; $i++) {
      $c = $calls[$i]
      if ($addAt -lt 0 -and $c.DeclaringType.Name -eq 'Inventory' -and $c.Name -eq 'AddItem' -and $c.Parameters.Count -gt 0 -and $c.Parameters[0].ParameterType.FullName -eq 'System.String' -and $c.ReturnType.Name -eq 'ItemData') { $addAt = $i }
      elseif ($addAt -ge 0 -and $applyAt -lt 0 -and $c.DeclaringType.Name -eq 'Gem' -and $c.Name -eq 'ApplyTo') { $applyAt = $i }
    }
    Report ($addAt -ge 0 -and $applyAt -gt $addAt) $req 'Aufbau von Give: erst Inventory.AddItem(Name, ...), danach Gem.ApplyTo'
    # Der Name, den Give an AddItem gibt, ist Kind.Id (damit ist Kind.Id der Prefab-Name des frischen Gegenstands).
    $ins = $give[0].Body.Instructions
    for ($i = 0; $i -lt $ins.Count; $i++) {
      if ($ins[$i].Operand -is [Mono.Cecil.FieldReference] -and $ins[$i].Operand.Name -eq 'Id' -and $ins[$i].Operand.DeclaringType.Name -eq 'Kind') { $kindArg = $true; break }
      if ($ins[$i].Operand -is [Mono.Cecil.MethodReference] -and $ins[$i].Operand.Name -eq 'AddItem') { break }
    }
    Report $kindArg $req 'Give gibt Gem.Kind.Id als Prefab-Namen an Inventory.AddItem'
    # Fingerabdruck wie Refs.Mark im Plugin, hier unabhaengig ueber Cecil aus den Metadaten gerechnet (nicht ueber die
    # Reflection einer Laufzeit). Stimmt er mit dem im Plugin hinterlegten ueberein, haengt er nur an Namen aus der DLL.
    $gm = Get-Mark $give[0]; $am = if ($apply.Count -eq 1) { Get-Mark $apply[0] } else { '-' }
    Report (($known -contains $gm) -and ($known -contains $am)) $req "Fingerabdruck wie im Plugin hinterlegt: Give $gm, ApplyTo $am"
  }
}

# ---- Valheim
$valheim = [ordered]@{
  'client-pov721' = Join-Path $Root 'client-pov721\valheim_Data\Managed\assembly_valheim.dll'
  'server-pov721' = Join-Path $Root 'server-pov721\valheim_server_Data\Managed\assembly_valheim.dll'
  'server'        = Join-Path $Root 'server\valheim_server_Data\Managed\assembly_valheim.dll'
}
foreach ($k in $valheim.Keys) {
  if (-not (Test-Path $valheim[$k])) { continue }
  $req = ($k -eq 'client-pov721')
  $mod = Read-Module $valheim[$k]
  "Valheim $k  $((Get-FileHash $valheim[$k] -Algorithm SHA256).Hash.Substring(0, 16))"
  $inv = $mod.GetType('Inventory')
  $add = @($inv.Methods | Where-Object { -not $_.IsStatic -and (Sig $_) -eq 'Boolean AddItem(ItemData)' })
  Report ($add.Count -eq 1) $req 'bool Inventory.AddItem(ItemData)'
  $byName = @($inv.Methods | Where-Object { $_.Name -eq 'AddItem' -and $_.Parameters.Count -eq 10 -and $_.Parameters[0].ParameterType.FullName -eq 'System.String' })
  $callsAdd = $false
  if ($byName.Count -eq 1) { $callsAdd = [bool]($byName[0].Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'AddItem' -and (Sig $_.Operand) -eq 'Boolean AddItem(ItemData)' }) }
  Report $callsAdd $req 'Inventory.AddItem(Name, ...) reicht den frischen Gegenstand an AddItem(ItemData)'
  Report ([bool]($inv.Methods | Where-Object { (Sig $_) -eq 'Boolean ContainsItem(ItemData)' })) $req 'bool Inventory.ContainsItem(ItemData)'
  Report ([bool]($mod.GetType('Humanoid').Methods | Where-Object { (Sig $_) -eq 'Inventory GetInventory()' })) $req 'Inventory Humanoid.GetInventory()'
  $item = $mod.GetType('ItemDrop').NestedTypes | Where-Object { $_.Name -eq 'ItemData' }
  Report ([bool]($item.Fields | Where-Object { $_.Name -eq 'm_customData' }) -and [bool]($item.Fields | Where-Object { $_.Name -eq 'm_dropPrefab' -and $_.FieldType.Name -eq 'GameObject' })) $req 'ItemData.m_customData, ItemData.m_dropPrefab'
  $awake = $mod.GetType('ItemDrop').Methods | Where-Object { $_.Name -eq 'Awake' }
  Report ([bool]($awake.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq 'm_dropPrefab' -and $_.OpCode.Name -eq 'stfld' })) $req 'ItemDrop.Awake setzt m_dropPrefab (Prefab-Name des frischen Gegenstands lesbar)'
}

# ---- PoV Pockets
$pk = Join-Path $Root 'client-pov721\BepInEx\plugins\Valorshine-PoVPockets\PoVPockets\PoVPockets.dll'
$mod = Read-Module $pk
"PoV Pockets  $((Get-FileHash $pk -Algorithm SHA256).Hash.Substring(0, 16))"
$plugin = $mod.GetType('PoVPockets.Plugin')
$bp = $plugin.CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'BepInPlugin' }
Report ($bp.ConstructorArguments[0].Value -eq 'local.PoVPockets' -and $bp.ConstructorArguments[2].Value -eq '1.1.0') $true "BepInPlugin local.PoVPockets 1.1.0 (ist $($bp.ConstructorArguments[0].Value) $($bp.ConstructorArguments[2].Value))"
$awake = $plugin.Methods | Where-Object { $_.Name -eq 'Awake' }
$ids = @(); $ins = $awake.Body.Instructions
for ($i = 1; $i -lt $ins.Count; $i++) { if ($ins[$i].Operand -is [Mono.Cecil.MethodReference] -and $ins[$i].Operand.DeclaringType.Name -eq 'Harmony' -and $ins[$i].Operand.Name -eq '.ctor' -and $ins[$i - 1].OpCode.Name -eq 'ldstr') { $ids += $ins[$i - 1].Operand } }
Report ($ids -contains 'local.PoVPockets') $true "Harmony-Id local.PoVPockets (ist $($ids -join ','))"
$patch = $mod.GetType('PoVPockets.AutoStore').NestedTypes | Where-Object { $_.Name -eq 'AddItemPatch' }
$hp = $patch.CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'HarmonyPatch' }
$target = '{0}.{1}({2})' -f $hp.ConstructorArguments[0].Value.Name, $hp.ConstructorArguments[1].Value, ((@($hp.ConstructorArguments[2].Value | ForEach-Object { $_.Value.Name })) -join ',')
Report ($target -eq 'Inventory.AddItem(ItemData)') $true "AutoStore+AddItemPatch zielt auf Inventory.AddItem(ItemData) (ist $target)"
$prio = @($patch.CustomAttributes) + @($patch.Methods | ForEach-Object { $_.CustomAttributes }) | Where-Object { $_.AttributeType.Name -eq 'HarmonyPriority' } | Select-Object -First 1
Report ($prio -and $prio.ConstructorArguments[0].Value -eq 600) $true "seine Prioritaet ist 600 (ist $($prio.ConstructorArguments[0].Value)), unsere 800"
$prefix = $patch.Methods | Where-Object { $_.Name -eq 'Prefix' }
Report ([bool]($prefix.Parameters | Where-Object { $_.Name -eq '__runOriginal' })) $true 'sein Prefix ueberspringt das Original ueber __runOriginal'
$store = $mod.GetType('PoVPockets.PocketStore').Methods | Where-Object { $_.Name -eq 'Store' }
Report ([bool]($store.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Clone' -and $_.Operand.DeclaringType.Name -eq 'PocketStore' })) $true 'PocketStore.Store lagert ueber PocketStore.Clone eine Kopie ein'

# ---- unser Plugin
$our = Join-Path $Root 'Tools\PoVPocketsJewelFix\dist\Senfdeckel-PoVPocketsJewelFix\PoVPocketsJewelFix.dll'
$mod = Read-Module $our
"PoV Pockets Jewel Fix  $((Get-FileHash $our -Algorithm SHA256).Hash)"
$fix = $mod.GetType('Senfdeckel.PoVPocketsJewelFix.Fix')
foreach ($s in 'Void GivePrefix(Player,Object)', 'Void AddItemPrefix(Inventory,ItemData)', 'Void GiveFinalizer(ItemData,Exception)') {
  Report ([bool]($fix.Methods | Where-Object { $_.IsStatic -and (Sig $_) -eq $s })) $true "Fix.$s"
}
$refsTo = @($mod.AssemblyReferences | ForEach-Object { $_.Name })
Report (-not ($refsTo -contains 'PathOfValheiman') -and -not ($refsTo -contains 'PoVPockets')) $true "keine feste Referenz auf PathOfValheiman oder PoVPockets (Referenzen: $($refsTo -join ', '))"

"ERGEBNIS: $($script:n) Stellen, $($script:bad) FEHLT"
if ($script:bad -gt 0) { exit 1 }
