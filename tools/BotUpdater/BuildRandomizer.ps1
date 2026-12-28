param($Metadata, $Options, $Shared, [string]$Output)

# Keep the upstream submodule pinned. Only the loadout factory and lifecycle
# entry points change in the Studio build. Fail if upstream moves an entry point.
$randomizer = 'addons/counterstrikesharp/plugins/BotRandomizer'
function Replace-Entry([string]$text, [string]$old, [string]$new) {
    if (!$text.Contains($old)) { throw "BotRandomizer entry point changed: $old" }
    return $text.Replace($old, $new)
}
$main = Get-Content "$randomizer/BotRandomizer.cs" -Raw
$main = Replace-Entry $main 'sealed class BotRandomizerPlugin' 'sealed partial class BotRandomizerPlugin'
$main = Replace-Entry $main 'LoadAttributeWriter();' "LoadAttributeWriter();`n        RegisterStudio();"
$round = 'private HookResult OnRoundPrestart(EventRoundPrestart @event, GameEventInfo info)'
$main = Replace-Entry ($main.Replace("`r`n", "`n")) "$round`n    {" "$round`n    {`n        ClearDrops();`n        ReloadStudio();"
$main = Replace-Entry $main '_roller.RollLoadout(team, music)' 'StudioLoadout(player, team, music)'
$main = Replace-Entry $main '_roller.RollLoadout((byte)@event.Team, music)' 'StudioLoadout(player, (byte)@event.Team, music)'
# Route the spawn, wearable, buy and delayed restore guards through one eligibility check.
# Leave intro preview matching and the upstream bot administration command scoped to bots.
$main = Replace-Entry $main 'player is not { IsValid: true, IsBot: true, IsHLTV: false }' '!CanStyle(player)'
$main = Replace-Entry $main 'player is not { IsValid: true, IsBot: true }' '!CanStyle(player)'
$main = Replace-Entry $main 'resolved is not { IsValid: true, IsBot: true, IsHLTV: false }' '!CanStyle(resolved)'
$main = Replace-Entry $main 'private static CCSPlayerController? GetPlayerFromItemServices' 'private CCSPlayerController? GetPlayerFromItemServices'
$main = Replace-Entry $main 'player is { IsValid: true, IsBot: true, IsHLTV: false } ? player : null' 'CanStyle(player) ? player : null'
$main = Replace-Entry $main '_roller.GetOrCreateWeapon(state.Loadout, weapon.DefIndex)' 'StudioWeapon(player, state.Loadout, weapon.DefIndex)'
$main = Replace-Entry $main 'preview.AgentItem.ItemDefinitionIndex = state.Loadout.AgentDefIndex;' 'if (state.Loadout.AgentDefIndex == 0) return; preview.AgentItem.ItemDefinitionIndex = state.Loadout.AgentDefIndex;'
$main = Replace-Entry $main 'if (state is null || player is null)' 'if (state is null || player is null || state.Loadout.MusicKit == 0)'
$main = Replace-Entry $main 'if ((scope & CosmeticScope.Agent) != 0)' 'if ((scope & CosmeticScope.Agent) != 0 && state.Loadout.AgentDefIndex != 0)'
$main = Replace-Entry $main 'if ((scope & CosmeticScope.MusicKit) != 0)' 'if ((scope & CosmeticScope.MusicKit) != 0 && state.Loadout.MusicKit != 0)'
$main = Replace-Entry $main 'if ((scope & CosmeticScope.Knife) != 0)' 'if ((scope & CosmeticScope.Knife) != 0 && state.Loadout.Knife.DefIndex != 0)'
$main = Replace-Entry $main 'if ((scope & CosmeticScope.Gloves) != 0)' 'if ((scope & CosmeticScope.Gloves) != 0 && state.Loadout.Glove.DefIndex != 0)'
$main = Replace-Entry $main '_applicator.ApplyKnife(player, pawn, state.Loadout.Knife);' '_applicator.ApplyKnife(player, pawn, state.Loadout.Knife, player.IsBot ? null : IsHostKnife);'
$main = Replace-Entry $main 'foreach (var player in Utilities.GetPlayers())' 'foreach (var player in GameRoster.Players())'
$main = Replace-Entry $main 'ModuleVersion => "1.3.5"' 'ModuleVersion => "1.3.5-studio.7"'
$main = Replace-Entry $main '_pendingRerolls.Remove(playerSlot);' "_pendingRerolls.Remove(playerSlot);`n        lastDrop.Remove(playerSlot);"
$global = 'global using BotStudio; global using System; global using System.Linq; global using System.Collections.Generic; global using System.IO; [assembly: System.Reflection.AssemblyVersion("2.0.0.0")]'
$roster = Get-Content 'addons/counterstrikesharp/plugins/BotCrosshair/GameRoster.cs' -Raw
$trees = @($Shared) + @([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($roster),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Get-Content "$PSScriptRoot/RoundKnifeDrops.cs" -Raw)),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($global),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($main, $null, 'BotRandomizer.cs'),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Get-Content "$PSScriptRoot/StudioRandomizer.cs" -Raw), $null, 'StudioRandomizer.cs'))
$trees += @(Get-ChildItem "$randomizer/Cosmetics" -Filter '*.cs' | ForEach-Object {
    $text = [IO.File]::ReadAllText($_.FullName)
    if ($_.Name -eq 'CosmeticRoller.cs') {
        $text = Replace-Entry $text 'GetOrCreateWeapon(BotCosmeticLoadout loadout, ushort defIndex)' 'GetOrCreateWeapon(BotCosmeticLoadout loadout, ushort defIndex, int paintId = 0)'
        $text = Replace-Entry $text 'var paint = PickWeaponPaint(weapon.Paints);' 'var paint = (paintId > 0 ? weapon.Paints.FirstOrDefault(p => p.PaintKit == paintId) : null) ?? PickWeaponPaint(weapon.Paints);'
    }
    if ($_.Name -eq 'CosmeticApplicator.cs') {
        $text = Replace-Entry $text 'sealed class CosmeticApplicator' 'sealed partial class CosmeticApplicator'
        $text = Replace-Entry $text '        KnifeSelection selection)' '        KnifeSelection selection, Func<CBasePlayerWeapon, bool>? hostKnife = null)'
        $text = Replace-Entry $text '                    SetTextureAttributes(' '                    if (selection.PaintKit > 0) SetTextureAttributes('
        $text = Replace-Entry $text 'if (weapon.DesignerName is not ("weapon_knife" or "weapon_knife_t"))' 'if (hostKnife != null ? !hostKnife(weapon) : weapon.DesignerName is not ("weapon_knife" or "weapon_knife_t"))'
    }
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text, $null, $_.Name)
})
$compiler = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('BotRandomizer',
    [Microsoft.CodeAnalysis.SyntaxTree[]]$trees, $Metadata, $Options)
$stream = [IO.MemoryStream]::new()
$result = $compiler.Emit($stream)
$result.Diagnostics | Where-Object Severity -ne Hidden | ForEach-Object { $_.ToString() }
if (!$result.Success) { throw 'BotRandomizer 编译失败。' }
New-Item -ItemType Directory -Path (Split-Path $Output) -Force | Out-Null
[IO.File]::WriteAllBytes((Join-Path $PWD $Output), $stream.ToArray())
$stream.Dispose()
