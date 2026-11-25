using System;
using System.Collections.Generic;

using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Skills.Buffs;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Models.Tasks.Skills;
using NLog;

namespace AAEmu.Game.Models.Game.Skills;

public enum EffectState
{
    Created,
    Acting,
    Finishing,
    Finished
}

public class Buff
{
    protected static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly object _lock = new();
    private Unit _sourceDeathSubscriber;
    private BuffAura _aura;
    internal BuffAura OriginAura { get; set; }
    internal HashSet<Buff> GrantingForms { get; set; }
    internal bool FormGrantOnly { get; set; }
    private int _finished;
    private long _scheduleVersion;
    internal long ScheduleVersion => Interlocked.Read(ref _scheduleVersion);

    public uint Index { get; set; }
    public Skill Skill { get; set; }
    public BuffTemplate Template { get; set; }
    public Unit Caster { get; set; }
    public SkillCaster SkillCaster { get; set; }
    public BaseUnit Owner { get; set; }
    public EffectState State { get; set; }
    public bool InUse { get; set; }
    public int Duration { get; set; }
    public int BaseDuration { get; set; }
    public double Tick { get; set; }
    internal double TickManaPayment { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public int Charge { get; set; }
    public bool Passive { get; set; }
    public ushort AbLevel { get; set; } // int в 1.2, ushort в 3+
    public BuffEvents Events { get; }
    public BuffTriggersHandler Triggers { get; }
    public Dictionary<uint, FactionsEnum> saveFactions { get; set; }
    public int Stack { get; set; } = 1; // для учета стака баффов в пакете SCBuffCreatedPacket
    public int Count { get; set; } = 1; // для учета стака баффов в AreaShape

    public Buff(IBaseUnit owner, IBaseUnit caster, SkillCaster skillCaster, BuffTemplate template, Skill skill, DateTime time)
    {
        Owner = (BaseUnit)owner;
        Caster = caster as Unit;
        SkillCaster = skillCaster;
        Template = template;
        Skill = skill;
        StartTime = time;
        EndTime = DateTime.MinValue;
        AbLevel = 1;
        Events = new BuffEvents();
        Triggers = new BuffTriggersHandler(this);
        saveFactions = new();
    }

    /// <summary>
    /// Инициализирует время начала, окончания и устанавливает Duration при необходимости.
    /// Этот метод используется как в UpdateEffect, так и в ScheduleEffect.
    /// </summary>
    private void InitializeTiming()
    {
        if (Duration == 0)
            Duration = Template.GetDuration(AbLevel);

        if (StartTime == DateTime.MinValue)
        {
            StartTime = DateTime.UtcNow;
            EndTime = StartTime.AddMilliseconds(Duration);
        }
    }

    /// <summary>
    /// Общая инициалиация эффекта: установка стартовых параметров и регистрация задачи на разрушение (dispel).
    /// </summary>
    private void InitializeEffect()
    {
        Interlocked.Increment(ref _scheduleVersion);
        Template.Start(Caster, Owner, this);
        InitializeTiming();

        Tick = Template.GetTick();
        if (Template.HasAura)
            _aura ??= new BuffAura(this);
        if (NextWakeDelay is { } delay)
            EffectTaskManager.AddDispelTask(this, delay);
    }

    internal double? NextWakeDelay
    {
        get
        {
            var interval = Tick > 0 ? Tick : _aura != null ? 1000d : 0d;
            return Duration > 0 ? interval > 0 ? Math.Min(interval, GetTimeLeft()) : GetTimeLeft()
                : interval > 0 ? interval : null;
        }
    }

    public void UpdateEffect()
    {
        InitializeEffect();
    }

    public void ScheduleEffect(bool replace)
    {
        switch (State)
        {
            case EffectState.Created:
                State = EffectState.Acting;
                InitializeEffect();

                if (Template.FactionId > 0 && Owner is Unit owner)
                {
                    Logger.Info($"Buff: buff={Template.BuffId}:{Index}, owner={owner.TemplateId}:{owner.ObjId}");
                    owner.SetFaction(Template.FactionId);
                }
                return;

            case EffectState.Acting:
                var expired = Duration > 0 && GetTimeLeft() <= 0;
                if (Tick > 0)
                    Template.TimeToTimeApply(Caster, Owner, this);
                if (!expired && (Tick > 0 || _aura != null))
                {
                    _aura?.Pulse();
                    return;
                }
                State = EffectState.Finishing;
                break;
        }

        if (State == EffectState.Finishing)
        {
            Finish(replace, expired: true);
        }
    }

    internal bool HasSameSource(Buff other) =>
        (SkillCaster?.ObjId ?? Caster?.ObjId) == (other.SkillCaster?.ObjId ?? other.Caster?.ObjId);

    internal void SyncSourceDeathSubscription()
    {
        lock (_lock)
        {
            var source = Template.RemoveOnSourceDead && !IsEnded() ? Caster : null;
            if (_sourceDeathSubscriber == source)
                return;
            if (_sourceDeathSubscriber != null)
                _sourceDeathSubscriber.Events.OnDeath -= SourceDied;
            _sourceDeathSubscriber = source;
            if (source != null)
                source.Events.OnDeath += SourceDied;
        }
    }

    private void SourceDied(object sender, OnDeathArgs args)
    {
        if (args.Victim == Caster)
            Exit();
    }

    internal void NotifyStackChanged()
    {
        Template.ApplyBonuses(Owner, this);
        if (!Passive)
            Owner.BroadcastPacket(new SCBuffUpdatedPacket(Owner.ObjId, Index, Stack, Charge), true);
    }

    public void OverwriteWith(Buff newBuff)
    {
        lock (_lock)
        {
            // Сохраняем оставшееся время до обновления StartTime
            var remaining = GetTimeLeft();
            // Обновляем параметры баффа
            Charge = newBuff.Charge;
            AbLevel = newBuff.AbLevel;
            Skill = newBuff.Skill;
            Caster = newBuff.Caster;
            SkillCaster = newBuff.SkillCaster;
            OriginAura = newBuff.OriginAura;
            SyncSourceDeathSubscription();
            BaseDuration = newBuff.BaseDuration;
            var now = DateTime.UtcNow;
            StartTime = now;

            // Обновляем Duration в зависимости от правила стекинга
            if (Template.StackRule == BuffStackRule.Extend)
            {
                Duration = (int)Math.Min((long)newBuff.Duration + (long)Math.Max(0, remaining),
                    Template.MaxLifeTime > 0 ? Template.MaxLifeTime : int.MaxValue);
                if (Stack < Template.MaxStack)
                    ++Stack;
            }
            else
            {
                Duration = newBuff.Duration;
            }

            EndTime = StartTime.AddMilliseconds(Duration);

            TaskManager.Instance.RemoveTasks(task =>
            {
                if (task is DispelTask dt && dt.Effect.Target is Buff buff)
                {
                    return buff == this;
                }
                return false;
            });
            SetInUse(true, true);
        }
    }

    public void Exit(bool replace = false) => Finish(replace, expired: false);

    private void Finish(bool replace, bool expired)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0)
            return;

        State = EffectState.Finished;
        InUse = false;
        try
        {
            if (expired)
                Events.OnTimeout(this, new OnTimeoutArgs());
            else
                Events.OnDispelled(this, new OnDispelledArgs());
        }
        finally
        {
            SyncSourceDeathSubscription();
            _aura?.End();
            Triggers.UnsubscribeEvents();
            Owner.Buffs.RemoveEffect(this);
            Template.Dispel(Caster, Owner, this, replace);
            if (Template.FactionId > 0 && Owner is NPChar.Npc npc)
                npc.SetFaction(npc.Template.FactionId);
            else if (Template.FactionId > 0 && Owner is Unit owner && saveFactions.Remove(owner.Id, out var original))
                owner.SetFaction(original);
        }
    }

    public void SetInUse(bool inUse, bool update)
    {
        InUse = inUse;
        if (update)
            UpdateEffect();
        else if (inUse)
            ScheduleEffect(false);
        else if (State != EffectState.Finished)
        {
            Exit();
        }
    }

    public bool IsEnded()
    {
        return State == EffectState.Finished || State == EffectState.Finishing;
    }

    public double GetTimeLeft()
    {
        if (Duration == 0)
            return -1;
        var time = (long)(StartTime.AddMilliseconds(Duration) - DateTime.UtcNow).TotalMilliseconds;
        return time > 0 ? time : 0;
    }

    public uint GetTimeElapsed()
    {
        var time = (uint)(DateTime.UtcNow - StartTime).TotalMilliseconds;
        return time > 0 ? time : 0;
    }

    public void WriteData(PacketStream stream)
    {
        var tickMs = Tick > 0 ? (long)(Tick / 10) : 0;
        var durationDiv10 = Template.StackRule is BuffStackRule.Extend or BuffStackRule.ChargeExtend
            ? BaseDuration / 10
            : Duration / 10;
        var elapsedDiv10 = (long)(GetTimeElapsed() / 10);
        stream.WritePisc(Charge, durationDiv10, elapsedDiv10, tickMs);
    }

    /// <summary>
    /// Поглощает заданное количество заряда. Остаток возвращается.
    /// При нулевом заряде происходит завершение баффа.
    /// </summary>
    public int ConsumeCharge(int value)
    {
        var consumed = Math.Min(Math.Max(0, value), Charge);
        var newCharge = Math.Max(0, Charge - value);
        value = Math.Max(0, value - Charge);
        Charge = newCharge;
        if (consumed > 0)
            Events.Absorbed(this, new OnAbsorbedArgs(consumed));

        if (Charge <= 0)
        {
            Exit(false);
        }

        return value;
    }
}
