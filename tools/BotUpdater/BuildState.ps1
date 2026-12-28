param($Metadata, $Options, [string]$Output)

# Preserve the upstream combat and map support while leaving air motion, spacing and stuck recovery to the engine.
$source='addons/counterstrikesharp/plugins/BotState'
$trees=@([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText('global using System; global using System.Collections.Generic; global using System.Linq; global using System.IO; global using System.Threading.Tasks;'))
function Remove-Block($text,$start,$end) {
    $a=$text.IndexOf($start)
    $b=$text.IndexOf($end,[Math]::Max(0,$a))
    if($a -lt 0 -or $b -le $a){throw "Smarter-Bot source changed at $start"}
    return $text.Remove($a,$b-$a)
}
foreach($file in Get-ChildItem $source -Filter '*.cs') {
    $s=[IO.File]::ReadAllText($file.FullName)
    $remove = switch($file.Name) {
        'BotState.Lifecycle.cs' { '        InstallBotBlindHook();','        RegisterEventHandler<EventPlayerBlind>(OnPlayerBlind);' }
        'BotState.Tick.cs' { '        ProcessFlashbangAvoidance();','            RecoverStuckBot(player, pawn, bot, idx, now, curIsAttacking);' }
    }
    foreach($line in $remove) {
        if(!$s.Contains($line)) {throw "Smarter-Bot source changed at $line"}
        $s=$s.Replace($line,'')
    }
    if($file.Name -eq 'BotState.Movement.cs') {
        $s=Remove-Block $s '        // Jump Crouch Forward/Backward' '        _prevInAir[idx] = inAir;'
    }
    if($file.Name -eq 'BotState.Behavior.cs') {
        $s=Remove-Block $s '        // Always dodge' '        // Teammate Stuck Fix'
        $s=Remove-Block $s '        // Teammate Stuck Fix' '    }'
    }
    if($file.Name -eq 'BotState.Combat.cs') {
        $s=Remove-Block $s '        if (curIsAttacking && _hasFiredThisAttack.Remove(idx))' '        // Avoid Confusion'
        $s=Remove-Block $s '        //Test Alert!' '        // Cancel Crouch After Attack'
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
