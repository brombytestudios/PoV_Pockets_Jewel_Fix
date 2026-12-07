<#
.SYNOPSIS
Offline-Test von PoV Pockets Jewel Fix gegen die echten DLLs: PoV 7.2.1 (und 7.0.2 als Auskunft), Valheim, PoV Pockets 1.1.0.

.DESCRIPTION
- Baut mit -Build zuerst das Plugin, dann immer test\bin\PocketsJewelFixTest.exe (x64, .NET Framework 4).
- Startet weder Server noch Client und aendert nichts in den Testkopien. Aus client-pov721 wird nur gelesen
  (Valheim-Managed und PoVPockets.dll, als Bytes geladen: keine Dateisperre). PoV 7.2.1 kommt aus dem entpackten Download,
  PoV 7.0.2 aus server-baur.
- Volle Ausgabe je Lauf in test\out\<lauf>.txt; auf der Konsole nur Ergebnis- und FAIL-Zeilen.
- -Only: Testnamen (Komma-Liste, * erlaubt), z. B. -Only '1*'.  -Runs: 721, 702 (Standard: beide).
#>
[CmdletBinding()]
param([string]$Only = '*', [string[]]$Runs = @('721', '702'), [switch]$Build)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$tool = Split-Path -Parent $here
$root = Split-Path -Parent (Split-Path -Parent $tool)
if ($Build) { & (Join-Path $tool 'Build-PoVPocketsJewelFix.ps1') | Out-Null }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$mods = Get-Content (Join-Path $root 'Tools\mods.json') -Raw | ConvertFrom-Json
$bep = $mods.packages | Where-Object { $_.kind -eq 'bepinex' } | Select-Object -First 1
$core = Join-Path $root ("downloads\{0}-{1}-{2}\extracted\BepInExPack_Valheim\BepInEx\core" -f $bep.namespace, $bep.name, $bep.version)
$buildManaged = Join-Path $root 'server\valheim_server_Data\Managed'
$runManaged = Join-Path $root 'client-pov721\valheim_Data\Managed'
$pov = @{
  '702' = Join-Path $root 'server-baur\BepInEx\plugins\treextr-PathOfValheiman\PathOfValheiman\PathOfValheiman.dll'
  '721' = Join-Path $root 'downloads\treextr-PathOfValheiman-7.2.1\extracted\plugins\PathOfValheiman\PathOfValheiman.dll'
}
$pockets = Join-Path $root 'client-pov721\BepInEx\plugins\Valorshine-PoVPockets\PoVPockets\PoVPockets.dll'
$ourDll = Join-Path $tool 'dist\Senfdeckel-PoVPocketsJewelFix\PoVPocketsJewelFix.dll'
foreach ($f in @($ourDll, $pockets, (Join-Path $runManaged 'assembly_valheim.dll'))) { if (-not (Test-Path $f)) { throw "Fehlt: $f" } }

$bin = Join-Path $here 'bin'; New-Item -ItemType Directory -Force $bin | Out-Null
$outDir = Join-Path $here 'out'; New-Item -ItemType Directory -Force $outDir | Out-Null
$exe = Join-Path $bin 'PocketsJewelFixTest.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warnaserror+ ("/out:" + $exe) ("/r:" + (Join-Path $core '0Harmony.dll')) ("/r:" + (Join-Path $core 'BepInEx.dll')) `
    ("/r:" + (Join-Path $buildManaged 'UnityEngine.CoreModule.dll')) ("/r:" + (Join-Path $buildManaged 'netstandard.dll')) `
    ("/r:" + (Join-Path $buildManaged 'assembly_valheim.dll')) ("/r:" + (Join-Path $buildManaged 'assembly_utils.dll')) (Join-Path $here 'PocketsJewelFixTest.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test-Exe nicht kompiliert.' }

# Zwei Test-Kopien, damit sich ausserhalb von Unity ueberhaupt ein Player-Objekt fuer PoVs Jewels.Give anlegen laesst.
# Sie liegen nur in test\bin\ref und werden nie verteilt; kein Methodenrumpf, den der Test ausfuehrt, ist veraendert.
# 1. assembly_valheim.dll: .NET Framework kann Schnittstellen mit Default-Methoden (IMonoUpdater, ISettingsTab) nicht laden,
#    damit auch Character und Player nicht. Die Kopie laesst nur diese Schnittstellen-Eintraege an den Klassen weg.
# 2. UnityEngine.CoreModule.dll: UnityEngine.Object..cctor ruft nur eine native Methode (Offset einer Instanz-Id), die es
#    ausserhalb von Unity nicht gibt. In der Kopie ist dieser eine statische Konstruktor leer.
$refDir = Join-Path $bin 'ref'; New-Item -ItemType Directory -Force $refDir | Out-Null
$stamp = Join-Path $refDir 'quelle.sha256.txt'
$srcHash = ((Get-FileHash (Join-Path $runManaged 'assembly_valheim.dll') -Algorithm SHA256).Hash + ' ' +
            (Get-FileHash (Join-Path $runManaged 'UnityEngine.CoreModule.dll') -Algorithm SHA256).Hash + ' v3')
if (-not (Test-Path (Join-Path $refDir 'assembly_valheim.dll')) -or -not (Test-Path (Join-Path $refDir 'UnityEngine.CoreModule.dll')) -or
    -not (Test-Path $stamp) -or ((Get-Content $stamp -Raw).Trim() -ne $srcHash)) {
  Add-Type -Path (Join-Path $core 'Mono.Cecil.dll')
  $res = New-Object Mono.Cecil.DefaultAssemblyResolver; $res.AddSearchDirectory($runManaged)
  $rp = New-Object Mono.Cecil.ReaderParameters; $rp.AssemblyResolver = $res; $rp.ReadingMode = [Mono.Cecil.ReadingMode]::Immediate

  $mod = [Mono.Cecil.ModuleDefinition]::ReadModule([System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes((Join-Path $runManaged 'assembly_valheim.dll'))), $rp)
  $bad = @{}
  foreach ($t in $mod.GetTypes()) { if ($t.IsInterface) { foreach ($md in $t.Methods) { if (-not $md.IsAbstract -and $md.Name -ne '.cctor') { $bad[$t.FullName] = 1 } } } }
  $n = 0
  foreach ($t in $mod.GetTypes()) { foreach ($i in @($t.Interfaces)) { if ($bad.ContainsKey($i.InterfaceType.FullName)) { [void]$t.Interfaces.Remove($i); $n++ } } }
  # Die statischen Konstruktoren von Character, Humanoid und Player rufen Unity-Natives (Animator.StringToHash usw.).
  # Der Test legt genau ein Player-Objekt ohne Konstruktor an und liest nur sein Inventar-Feld: diese drei .cctor sind leer.
  $emptied = @()
  foreach ($name in 'Character', 'Humanoid', 'Player') {
    $cc = $mod.GetType($name).Methods | Where-Object { $_.Name -eq '.cctor' }
    if ($cc) {
      $cc.Body.Instructions.Clear(); $cc.Body.ExceptionHandlers.Clear(); $cc.Body.Variables.Clear()
      $cc.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret); $emptied += $name
    }
  }
  $mod.Write((Join-Path $refDir 'assembly_valheim.dll'))
  Write-Host ("Test-Kopie assembly_valheim.dll: {0} Schnittstellen-Eintraege weggelassen ({1}); .cctor geleert: {2}" -f $n, (($bad.Keys | Sort-Object) -join ', '), ($emptied -join ', '))

  $mod = [Mono.Cecil.ModuleDefinition]::ReadModule([System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes((Join-Path $runManaged 'UnityEngine.CoreModule.dll'))), $rp)
  $cctor = $mod.GetType('UnityEngine.Object').Methods | Where-Object { $_.Name -eq '.cctor' }
  $before = $cctor.Body.Instructions.Count
  $cctor.Body.Instructions.Clear(); $cctor.Body.ExceptionHandlers.Clear(); $cctor.Body.Variables.Clear()
  $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
  $mod.Write((Join-Path $refDir 'UnityEngine.CoreModule.dll'))
  Write-Host ("Test-Kopie UnityEngine.CoreModule.dll: UnityEngine.Object..cctor geleert ({0} Anweisungen)" -f $before)
  $res.Dispose()
  $srcHash | Set-Content $stamp -Encoding ASCII
}

"Plugin:  {0}  {1}" -f (Get-FileHash $ourDll -Algorithm SHA256).Hash, $ourDll | Write-Host
"Pockets: {0}  {1}" -f (Get-FileHash $pockets -Algorithm SHA256).Hash, $pockets | Write-Host
$fail = 0
foreach ($r in $Runs) {
  $povDll = $pov[$r]
  if (-not (Test-Path $povDll)) { Write-Host "[$r] PoV-DLL fehlt: $povDll"; $fail++; continue }
  $dirs = @($core, $refDir, $runManaged, (Split-Path -Parent $povDll)) -join ';'
  $log = Join-Path $outDir ("$r.txt")
  $ErrorActionPreference = 'Continue'
  & $exe $dirs $povDll $ourDll $pockets $Only 2>&1 | ForEach-Object { "$_" } | Set-Content $log -Encoding UTF8
  $code = $LASTEXITCODE
  $ErrorActionPreference = 'Stop'
  if ($code -ne 0) { $fail++ }
  Write-Host ("[{0}] Exit {1}  PoV {2}" -f $r, $code, (Get-FileHash $povDll -Algorithm SHA256).Hash)
  Get-Content $log | Where-Object { $_ -match '^(ERGEBNIS|FAIL|FEHLER)' } | Select-Object -First 40 | ForEach-Object { Write-Host "   $_" }
}
if ($fail -gt 0) { Write-Host "Fehlgeschlagene Laeufe: $fail"; exit 1 } else { Write-Host 'Alle Laeufe gruen.' }
