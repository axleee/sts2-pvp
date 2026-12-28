using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Models;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>Routes duel presentation to the game's FMOD mixer and volume settings.</summary>
internal static class NativeCombatAudio
{
    internal static void PlayCard() => Play("event:/sfx/ui/cards/card_movement_B_play_into_discard");
    internal static void Handoff(CharacterModel character) => Play(character.CharacterTransitionSfx, 0.75f);
    internal static void Forged(bool first) => Play(first
        ? "event:/sfx/characters/regent/regent_forge"
        : "event:/sfx/characters/regent/regent_refine");

    internal static void Impact(CombatEvent item, string? cardId = null, bool blockBroken = false)
    {
        var recipe = cardId is null ? null : NativeCardCapture.Presentation(cardId);
        if (item.Kind == CombatEventKind.Hit)
            PlayCue(recipe?.HitSfx, recipe?.TemporaryHitSfx);
        var cue = item.Kind switch
        {
            CombatEventKind.Block when item.Amount > 0 => "event:/sfx/block_gain",
            CombatEventKind.Debuff when item.Amount > 0 => "event:/sfx/debuff",
            CombatEventKind.DoomExecution => "event:/sfx/characters/necrobinder/necrobinder_doom_kill",
            _ when blockBroken => "event:/sfx/block_break",
            _ when item.Blocked > 0 || item.Shielded > 0 => "event:/sfx/block_hit",
            _ => null
        };
        Play(cue);
    }

    internal static void PlayCue(string? cue, string? temporary)
    {
        if (!string.IsNullOrEmpty(cue))
            Play(cue);
        else if (!string.IsNullOrEmpty(temporary))
            NDebugAudioManager.Instance?.Play(temporary, 1f, 0);
    }

    private static void Play(string? cue, float volume = 1)
    {
        if (!string.IsNullOrEmpty(cue))
            SfxCmd.Play(cue, volume);
    }
}
