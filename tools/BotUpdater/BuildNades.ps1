param($Metadata, $Options, [string]$Output)

# Use the pinned upstream lineups, release positions and projectile velocities.
# Keep the previously requested fix for real flash blindness.
$source = 'addons/counterstrikesharp/plugins/NadeSystem'
$trees = @(foreach ($file in Get-ChildItem $source -Filter '*.cs') {
    $s = [IO.File]::ReadAllText($file.FullName)
    if ($file.Name -eq 'NadeSystemPlugin.Lifecycle.cs') {
        $before = 'RegisterEventHandler<EventPlayerBlind>(OnPlayerBlind);'
        if (!$s.Contains($before)) { throw 'Upstream blindness hook changed' }
        $s = $s.Replace($before, '// Keep the engine blind event and visual duration.')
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
