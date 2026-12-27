param($Metadata, $Options, [string]$Output)

# Compile the pinned decision code with real inventory throws in place of projectile factories.
$source = 'addons/counterstrikesharp/plugins/NadeSystem'
function Replace-Once($s, $before, $after) {
    if ($s.IndexOf($before) -lt 0 -or $s.IndexOf($before) -ne $s.LastIndexOf($before)) { throw "NadeSystem source changed at $before" }
    $s.Replace($before, $after)
}
function Cut-Between($s, $start, $end) {
    $first = $s.IndexOf($start)
    $last = $s.IndexOf($end, [Math]::Max($first, 0))
    if ($first -lt 0 -or $last -lt 0) { throw "Missing NadeSystem block $start" }
    $s.Remove($first, $last - $first)
}
$trees = @(foreach ($file in Get-ChildItem $source -Filter '*.cs') {
    $s = [IO.File]::ReadAllText($file.FullName).Replace("`r`n", "`n")
    switch ($file.Name) {
        'NadeSystemPlugin.Lifecycle.cs' {
            $s = Replace-Once $s 'RegisterEventHandler<EventPlayerBlind>(OnPlayerBlind);' '// Keep the engine blind event and visual duration.'
        }
        'NadeSystem.cs' {
            $s = Replace-Once $s '"1.2.3"' '"1.2.3-studio.1"'
            $s = Cut-Between $s '    // CSmokeGrenadeProjectile::Create(' "`n}"
        }
        'NadeSystemPlugin.Replay.cs' {
            $s = Replace-Once $s 'if (deductMoney)' 'int issued = RequestThrow(bot, g); if (issued == 0) return;
        if (issued == 2 && deductMoney)'
            $s = Replace-Once $s 'SpendLockedNadeMoney(botIdx, cost);' 'if (issued == 2) SpendLockedNadeMoney(botIdx, cost);'
            $s = Replace-Once $s 'SpawnProjectile(bot, g);' ''
            $s = Cut-Between $s '    // * Creates a grenade projectile' "`n}"
        }
        'NadeSystemPlugin.SpecialGrenades.cs' {
            $s = Cut-Between $s '        var vel = velocity' '    // * Triggers defensive'
            $s = Replace-Once $s '    // * Triggers defensive' "    }`n`n    // * Triggers defensive"
            $s = Replace-Once $s "        if (deduct)`n        {" '        int issued = RequestThrow(bot, gtype, 0, 0, -1, true);
        if (issued == 0) return;
        if (issued == 2 && deduct)
        {'
            $s = Replace-Once $s "            if (deduct)`n            {" '            int issued = RequestThrow(victim, g);
            if (issued == 0) continue;
            if (issued == 2 && deduct)
            {'
            $s = $s.Replace('SpendLockedNadeMoney(botIdx, cost);','if (issued == 2) SpendLockedNadeMoney(botIdx, cost);')
            $s = Replace-Once $s 'SpawnProjectile(victim, g);' ''
        }
        'NadeSystemPlugin.ZoneDetection.cs' {
            $s = Replace-Once $s 'RegisterCooldown(g.Id, "decoy");' 'if (RequestThrow(bot, g, false) == 0) continue;
                    RegisterCooldown(g.Id, "decoy");'
            $s = Replace-Once $s 'SpawnProjectile(bot, g);' ''
        }
    }
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($s, $null, $file.Name)
})
$bridge = Get-Content "$PSScriptRoot/NadeRequests.cs" -Raw
$trees += [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($bridge)
$compile = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('NadeSystem',
    [Microsoft.CodeAnalysis.SyntaxTree[]]$trees, $Metadata, $Options)
$stream = [IO.MemoryStream]::new()
try {
    $result = $compile.Emit($stream)
    if (!$result.Success) { throw ($result.Diagnostics -join "`n") }
    New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $PWD $Output), $stream.ToArray())
} finally { $stream.Dispose() }
