using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using StsPvp.Combat;

namespace StsPvp;

internal sealed class DuelCreatureDisplay
{
    internal NCreature Actor { get; }
    private readonly NHealthBar bar;
    // The forecast HP loss is drawn the way the native bar previews poison: a copy of the native
    // HP foreground (same rounded nine-patch) over the part of the bar that would be lost, here a
    // pale gold that breathes, so it reads as a forecast and never as damage already taken.
    private readonly Control projectedLoss;
    private readonly Control foregroundContainer;
    private static readonly Color ProjectedTint = new("f3dfae");
    private readonly Label forecast = ArenaStyle.Label("", 17, ArenaStyle.Gold);

    private readonly bool opposingPlayer;
    private static Dictionary<string, PowerModel>? powersById;

    internal DuelCreatureDisplay(NCreature actor, bool opposingPlayer = false)
    {
        Actor = actor;
        this.opposingPlayer = opposingPlayer;
        // NCreature normally treats every nonlocal player as a cooperative teammate:
        // its focus handlers alternate which player's health bar stays on screen.
        // This visual flag is independent of player identity and enemy targeting.
        if (opposingPlayer)
            AccessTools.Field(typeof(NCreature), "_isRemotePlayerOrPet").SetValue(actor, false);
        var state = actor.GetNode<NCreatureStateDisplay>("%HealthBar");
        state.AnimateIn(HealthBarAnimMode.None);
        bar = state.GetNode<NHealthBar>("%HealthBar");
        var track = bar.HpBarContainer;
        var hpForeground = bar.GetNode<Control>("%HpForeground");
        foregroundContainer = hpForeground.GetParent<Control>();
        projectedLoss = (Control)hpForeground.Duplicate((int)Node.DuplicateFlags.UseInstantiation);
        projectedLoss.Name = "ProjectedHpLoss";
        projectedLoss.UniqueNameInOwner = false;
        projectedLoss.MouseFilter = Control.MouseFilterEnum.Ignore;
        projectedLoss.SelfModulate = ProjectedTint;
        foregroundContainer.AddChild(projectedLoss);
        foregroundContainer.MoveChild(projectedLoss, hpForeground.GetIndex() + 1);
        var breathe = projectedLoss.CreateTween().SetLoops();
        breathe.TweenProperty(projectedLoss, "modulate:a", 0.4f, 0.75).From(0.8f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        breathe.TweenProperty(projectedLoss, "modulate:a", 0.8f, 0.75)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        forecast.Name = "PlanningForecast";
        forecast.MouseFilter = Control.MouseFilterEnum.Ignore;
        forecast.HorizontalAlignment = HorizontalAlignment.Center;
        forecast.AddThemeConstantOverride("outline_size", 5);
        track.AddChild(forecast);
        forecast.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        forecast.OffsetLeft = -220;
        forecast.OffsetRight = 220;
        forecast.OffsetTop = -34;
        forecast.OffsetBottom = -6;
        ClearForecast();
    }

    internal void Update(PlayerView view, PlayerView? attacker = null)
    {
        // The native creature starts at the character's max HP; the duel's can differ (a Blitz
        // run's, Feed). Native plays read it back (NativePlanningSnapshot), so keep it the duel's.
        if (view.MaxHealth > 0 && Actor.Entity.MaxHp != view.MaxHealth)
            Actor.Entity.SetMaxHpInternal(view.MaxHealth);
        SetVitals(view.Health, view.Block);
        SetPower<WeakPower>(view.Weak + (attacker?.WeakAppliedThisRound ?? 0));
        SetPower<VulnerablePower>(attacker?.ProjectedOpponentVulnerable ?? view.Vulnerable);
        SetPower<StrengthPower>(view.Strength);
        SetPower<DexterityPower>(view.Dexterity);
        SetPower<PoisonPower>(attacker?.ProjectedOpponentPoison ?? view.Poison);
        SetPower<DoomPower>(attacker?.ProjectedOpponentDoom ?? view.Doom);
        SetPower<DebilitatePower>(view.Debilitate);
        SetPower<HangPower>(view.Hang);
        SetPower<ShrinkPower>(view.Shrink);
        SetDefenses(attacker?.ProjectedOpponentBuffer ?? view.Buffer,
            attacker?.ProjectedOpponentIntangible ?? view.Intangible);
        SetPower<ThornsPower>(view.Thorns);
        SetPower<AimPower>(view.Aim);
        SetPower<FocusPower>(view.Focus);
        SetPower<MasterPlannerPower>(view.MasterPlanner ? 1 : 0);
        SetPower<VigorPower>(view.Vigor);
        // The local creature carries its real hosted powers. The opponent's
        // public ones (as of the round start) are shown as inert copies; the
        // hook filter in NativeDuelExecution keeps them from acting here.
        if (opposingPlayer)
            SyncHostedPowers(view.HostedPowers);
        bar.RefreshValues();
    }

    private void SyncHostedPowers(IReadOnlyList<DuelPowerView> hosted)
    {
        var entity = Actor.Entity;
        foreach (var power in entity.Powers.Where(power => !NativeCardAdmission.IsModeledPower(power) &&
                     power is not ImpaledPower && hosted.All(item => item.Id != power.Id.Entry)).ToArray())
            power.RemoveInternal();
        powersById ??= ModelDb.AllPowers.GroupBy(power => power.Id.Entry).ToDictionary(group => group.Key, group => group.First());
        foreach (var item in hosted)
        {
            var existing = entity.Powers.FirstOrDefault(power => power.Id.Entry == item.Id);
            if (existing is null)
            {
                if (item.Amount != 0 && powersById.TryGetValue(item.Id, out var model))
                    model.ToMutable().ApplyInternal(entity, item.Amount, true);
            }
            else if (existing.Amount != item.Amount)
                existing.SetAmount(item.Amount, true);
        }
    }

    internal void SetDefenses(int buffer, int intangible)
    {
        SetPower<BufferPower>(buffer);
        SetPower<IntangiblePower>(intangible);
    }

    private void Reduce<T>() where T : PowerModel => SetPower<T>(Math.Max(0, Actor.Entity.GetPowerAmount<T>() - 1));

    internal void ConsumeBuffer() => Reduce<BufferPower>();
    internal void ConsumePoison() => Reduce<PoisonPower>();

    internal void TickDurations()
    {
        Reduce<VulnerablePower>();
        Reduce<DebilitatePower>();
        Reduce<WeakPower>();
        Reduce<ShrinkPower>();
        Reduce<IntangiblePower>();
    }

    internal void SetVitals(int hp, int block)
    {
        var entity = Actor.Entity;
        if (entity.CurrentHp != hp)
            entity.SetCurrentHpInternal(Math.Max(0, hp));
        var delta = Math.Max(0, block) - entity.Block;
        if (delta > 0) entity.GainBlockInternal(delta);
        if (delta < 0) entity.LoseBlockInternal(-delta);
        bar.RefreshValues();
    }

    private void SetPower<T>(int amount) where T : PowerModel
    {
        var entity = Actor.Entity;
        var power = entity.GetPower<T>();
        if (power is null)
        {
            if (amount != 0)
                ModelDb.Power<T>().ToMutable().ApplyInternal(entity, amount, true);
        }
        else if (amount == 0)
            power.RemoveInternal();
        else if (power.Amount != amount)
            power.SetAmount(amount, true);
    }

    internal void GainDebuff(string label, int amount)
    {
        var entity = Actor.Entity;
        switch (label)
        {
            case "Weak": SetPower<WeakPower>(entity.GetPowerAmount<WeakPower>() + amount); break;
            case "Vulnerable": SetPower<VulnerablePower>(entity.GetPowerAmount<VulnerablePower>() + amount); break;
            case "Poison": SetPower<PoisonPower>(entity.GetPowerAmount<PoisonPower>() + amount); break;
            case "Shrink": SetPower<ShrinkPower>(entity.GetPowerAmount<ShrinkPower>() + amount); break;
            case "Doom": SetPower<DoomPower>(entity.GetPowerAmount<DoomPower>() + amount); break;
        }
        bar.RefreshValues();
    }

    internal void ClearForecast()
    {
        projectedLoss.Hide();
        forecast.Hide();
    }

    internal void Forecast(PlayerView viewer, PlayerView opponent, bool planning)
    {
        ClearForecast();
        if (!planning) return;
        var details = new List<string>();
        if (viewer.ProjectedOpponentHealth != opponent.Health)
        {
            ShowProjectedLoss(opponent, viewer.ProjectedOpponentHealth);
            details.Add($"{viewer.ProjectedOpponentHealth} HP");
        }
        if (viewer.ProjectedOpponentBlock != opponent.Block) details.Add($"{viewer.ProjectedOpponentBlock} Block");
        if (viewer.ProjectedOpponentShield != opponent.Shield) details.Add($"{viewer.ProjectedOpponentShield} Osty");
        if (viewer.ProjectedOpponentBuffer != opponent.Buffer) details.Add($"{viewer.ProjectedOpponentBuffer} Buffer");
        if (viewer.ProjectedOpponentVulnerable != opponent.Vulnerable) details.Add($"{viewer.ProjectedOpponentVulnerable} Vulnerable");
        if (viewer.ProjectedOpponentPoison != opponent.Poison) details.Add($"{viewer.ProjectedOpponentPoison} Poison");
        if (viewer.ProjectedOpponentDoom != opponent.Doom) details.Add($"{viewer.ProjectedOpponentDoom} Doom");
        if (viewer.WeakAppliedThisRound > 0) details.Add($"{opponent.Weak + viewer.WeakAppliedThisRound} Weak");
        if (details.Count > 0)
        {
            forecast.Text = $"Projected  ·  {string.Join("  ·  ", details)}";
            forecast.Show();
        }
    }

    internal void ForecastRetaliation(PlayerView owner)
    {
        ClearForecast();
        if (owner.ProjectedRetaliationHealthLoss <= 0) return;
        var health = Math.Max(0, owner.Health - owner.ProjectedRetaliationHealthLoss);
        ShowProjectedLoss(owner, health);
        forecast.Text = $"Retaliation  ·  Projected {health} HP";
        forecast.Show();
    }

    private void ShowProjectedLoss(PlayerView actual, int forecastHp)
    {
        // Keep the creature's actual HP and targetability, including a lethal preview. Same
        // geometry as the native poison preview: the segment's rounded left cap overlaps the
        // remaining HP by its patch margin.
        if (actual.MaxHealth <= 0 || actual.Health <= 0)
            return;
        var width = foregroundContainer.Size.X;
        float Fg(int hp) => Math.Max((float)hp / actual.MaxHealth * width, hp > 0 ? 12f : 0f);
        projectedLoss.OffsetLeft = forecastHp <= 0 ? 0f : Math.Max(0f, Fg(forecastHp) - ((projectedLoss as NinePatchRect)?.PatchMarginLeft ?? 0));
        projectedLoss.OffsetRight = Fg(actual.Health) - width;
        projectedLoss.Show();
    }
}
