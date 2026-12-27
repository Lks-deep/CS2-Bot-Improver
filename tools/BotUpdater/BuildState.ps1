param($Metadata, $Options, [string]$Output)

# Retain the pinned Smarter-Bot behavior and let the engine handle flash avoidance and blindness.
$source='addons/counterstrikesharp/plugins/BotState'
$trees=@([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText('global using System; global using System.Collections.Generic; global using System.Linq; global using System.IO; global using System.Threading.Tasks;'))
foreach($file in Get-ChildItem $source -Filter '*.cs') {
    $s=[IO.File]::ReadAllText($file.FullName)
    $remove = switch($file.Name) {
        'BotState.Lifecycle.cs' { '        InstallBotBlindHook();','        RegisterEventHandler<EventPlayerBlind>(OnPlayerBlind);' }
        'BotState.Tick.cs' { '        ProcessFlashbangAvoidance();' }
    }
    foreach($line in $remove) {
        if(!$s.Contains($line)) {throw "Smarter-Bot source changed at $line"}
        $s=$s.Replace($line,'')
    }
    if($file.Name -eq 'BotState.Tick.cs') { $s=$s.Replace('if (pawn == null || !pawn.IsValid)','if (pawn == null || !pawn.IsValid || pawn.BlindUntilTime > Server.CurrentTime)') }
    $trees += [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($s,$null,$file.Name)
}
$compile=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('BotState',[Microsoft.CodeAnalysis.SyntaxTree[]]$trees,$Metadata,$Options)
$stream=[IO.MemoryStream]::new()
try {
    $result=$compile.Emit($stream)
    if(!$result.Success){throw ($result.Diagnostics -join "`n")}
    New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $PWD $Output),$stream.ToArray())
} finally { $stream.Dispose() }
