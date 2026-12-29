param($Metadata, $Options, [string]$Output)

# Use the pinned lineup selection and cooldowns with engine-owned grenade inventory.
$source = 'addons/counterstrikesharp/plugins/NadeSystem'
$inventoryReplay = Get-Content -Raw "$PSScriptRoot/NadeInventoryReplay.cs.inc"
$trees = @(foreach ($file in Get-ChildItem $source -Filter '*.cs') {
    if ($file.Name -in @('NadeSystemPlugin.SpecialGrenades.cs','NadeSystemPlugin.Audio.cs')) { continue }
    $s = [IO.File]::ReadAllText($file.FullName)
    if ($file.Name -eq 'NadeSystemPlugin.Lifecycle.cs') {
        foreach ($before in 'RegisterEventHandler<EventPlayerBlind>(OnPlayerBlind);',
            'RegisterEventHandler<EventBombBegindefuse>(OnBombBeginDefuse);',
            'RegisterEventHandler<EventBombBeginplant>(OnBombBeginPlant);',
            'RegisterEventHandler<EventPlayerHurt>(OnPlayerHurt);') {
            if (!$s.Contains($before)) { throw "Upstream grenade hook changed: $before" }
            $s = $s.Replace($before, '')
        }
    }
    if ($file.Name -eq 'NadeSystemPlugin.Replay.cs') {
        $limit = $s.IndexOf('// ── Account check')
        if ($limit -lt 0) { throw 'Upstream grenade limits changed' }
        $s = $s.Substring(0, $limit).Replace('private void TryReplay(', 'private bool TryReplay(').
            Replace('return;', 'return false;') + $inventoryReplay
    }
    if ($file.Name -eq 'NadeSystemPlugin.Decision.cs') {
        $call = '        TryReplay(bot, g, allControllers);'
        if (!$s.Contains($call)) { throw 'Upstream situational grenade decision changed' }
        $s = $s.Replace('private void TryConditionalReplay(', 'private bool TryConditionalReplay(').
            Replace('return;', 'return false;').Replace($call, '        return TryReplay(bot, g, allControllers);')
    }
    if ($file.Name -eq 'NadeSystemPlugin.ZoneDetection.cs') {
        $start = $s.IndexOf('// DECOY: handled entirely here')
        $end = $s.IndexOf('// Not DECOY')
        if ($start -lt 0 -or $end -le $start) { throw 'Upstream decoy path changed' }
        $s = $s.Remove($start, $end - $start).Insert($start, "if (gtype == `"decoy`") continue;`r`n                ")
        $distance = 'if (MathF.Abs(dz) > 85f) continue;'
        $s = $s.Replace($distance, $distance + "`r`n                if (!OwnsLineupGrenade(pawn, gtype)) continue;").
            Replace('TryReplay(bot, g, allControllers);', 'if (TryReplay(bot, g, allControllers)) break;').
            Replace('TryConditionalReplay(bot, g, allControllers);', 'if (TryConditionalReplay(bot, g, allControllers)) break;').
            Replace('break; // one grenade trigger per bot per scan', '')
        $s = $s -replace 'TryConditionalReplay\(bot, g, allControllers, flashEvaluation\);[ \t]*\r?\n\s*break;',
            "if (TryConditionalReplay(bot, g, allControllers, flashEvaluation)) break;`r`n                        continue;"
    }
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($s, $null, $file.Name)
})
$compile = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('NadeSystem',
    [Microsoft.CodeAnalysis.SyntaxTree[]]$trees, $Metadata, $Options)
$stream = [IO.MemoryStream]::new()
try {
    $result = $compile.Emit($stream)
    if (!$result.Success) { throw ($result.Diagnostics -join "`n") }
    New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $PWD $Output), $stream.ToArray())
} finally { $stream.Dispose() }
