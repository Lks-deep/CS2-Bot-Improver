param($Metadata, $Options, [string]$Output)

# Preserve upstream combat, map support and navigation retries. Restore the
# original teammate-wait reset so bots do not freeze behind one another.
$source='addons/counterstrikesharp/plugins/BotState'
$trees=@([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText('global using System; global using System.Collections.Generic; global using System.Linq; global using System.IO; global using System.Threading.Tasks;'))
function Remove-Block($text,$start,$end,[string]$replacement='') {
    $a=$text.IndexOf($start)
    $b=$text.IndexOf($end,[Math]::Max(0,$a))
    if($a -lt 0 -or $b -le $a){throw "Smarter-Bot source changed at $start"}
    return $text.Remove($a,$b-$a).Insert($a,$replacement)
}
foreach($file in Get-ChildItem $source -Filter '*.cs') {
    $s=[IO.File]::ReadAllText($file.FullName)
    $remove = switch($file.Name) {
        'BotState.Lifecycle.cs' {
            '        InstallBotBlindHook();','        RegisterEventHandler<EventPlayerBlind>(OnPlayerBlind);',
            '        ReleaseKnifeLocks();','        _eliminationHandled = false;'
        }
        'BotState.Tick.cs' { '        ProcessFlashbangAvoidance();' }
    }
    foreach($line in $remove) {
        if(!$s.Contains($line)) {throw "Smarter-Bot source changed at $line"}
        $s=$s.Replace($line,'')
    }
    if($file.Name -eq 'BotState.Lifecycle.cs') {
        # Studio owns post-kill weapon timing. Keep the immediate defuse recovery.
        $s=Remove-Block $s '        bool alreadyHandled = _eliminationHandled;' '        return HookResult.Continue;' `
            ('        RestoreDefuseAfterElimination(victim.Slot, victimTeam);' + "`r`n")
    }
    if($file.Name -eq 'BotState.Weapons.cs') {
        $s=Remove-Block $s '    private readonly HashSet<int> _knifeLockedBotSlots' '    // Cancels a reload'
        $s=$s.Replace('    private const ulong InspectButtonMask = (ulong)PlayerButtons.Inspect;','')
    }
    if($file.Name -eq 'BotState.Movement.cs') {
        $s=Remove-Block $s '        // Jump Crouch Forward/Backward' '        _prevInAir[idx] = inAir;'
        $s=Remove-Block $s '            ref float jumpTimestamp' '            // Manual Stuck State'
        $s=Remove-Block $s '                int jumpCount' '                CountdownTimer repathTimer'
        $s=$s.Replace('                    ResetLookAroundForBot(player);','')
    }
    if($file.Name -eq 'BotState.Behavior.cs') {
        # Keep the native teammate-wait reset. Without it, several bots wait
        # behind one another at a corner and never advance into the site.
        $s=Remove-Block $s '        // Always dodge' '        // Teammate Stuck Fix'
    }
    if($file.Name -eq 'BotState.Combat.cs') {
        $s=Remove-Block $s '        if (curIsAttacking && _hasFiredThisAttack.Remove(idx))' '        // Avoid Confusion'
        $s=Remove-Block $s '        //Test Alert!' '        // Cancel Crouch After Attack'
    }
    if($file.Name -eq 'BotState.Tick.cs') { $s=$s.Replace('if (pawn == null || !pawn.IsValid)','if (pawn == null || !pawn.IsValid || pawn.BlindUntilTime > Server.CurrentTime)') }
    if($file.Name -eq 'BotState.Tick.cs') {
        $call='            RecoverStuckBot(player, pawn, bot, idx, now, curIsAttacking);'
        $s=$s.Replace($call, '            if (player.PawnIsAlive && liveRound)' + "`r`n    " + $call)
        $s=$s.Replace('        ExpireReveals(Server.CurrentTime);','        ExpireReveals(Server.CurrentTime);' +
            "`r`n        bool liveRound = Utilities.GetGameRules() is { FreezePeriod: false, WarmupPeriod: false };")
    }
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
