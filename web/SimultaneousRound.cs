using GiftPinball;

namespace PinballWeb;

internal sealed class SimultaneousRound
{
    private readonly Entry[] balls, steppingOrder;
    private readonly HashSet<int> available, pending;
    private readonly List<RoundClaim> claims = new();
    private RoundClaim[] claimSnapshot = Array.Empty<RoundClaim>();

    public SimultaneousRound(DrawSession session, PinballGame template, Random random, double power, Action<PinballImpact> impact)
    {
        int start = session.Drawn.Count;
        available = session.GiftPool.Except(session.Drawn).ToHashSet();
        pending = new HashSet<int>();
        balls = new Entry[session.PrizeCount - start];
        for (int slot = 0; slot < balls.Length; slot++)
        {
            int turn = start + slot;
            var entry = new Entry(session.PlayerAt(turn), new PinballGame(random, template));
            pending.Add(entry.Player);
            int? preset = session.UsesPreset ? session.Preset[turn] : null;
            entry.Ball.CanEnterGift = gift => preset.HasValue ? gift == preset && available.Contains(gift) : CanTake(entry.Player, gift);
            entry.Ball.GiftEntered += gift => Claim(entry, gift);
            balls[slot] = entry;
        }

        steppingOrder = balls.ToArray();
        random.Shuffle(steppingOrder);
        Lead = balls[0].Ball;
        Lead.Impact += impact;
        foreach (Entry entry in balls)
        {
            entry.Ball.Launch(power);
            if (entry.Ball != Lead)
                entry.Ball.Impact += impact;
        }
    }

    public PinballGame Lead { get; private set; }
    public bool Finished { get; private set; }
    public bool Returned => Finished && claims.Count == 0;

    public void Step(double dt)
    {
        PinballGame lead = null;
        foreach (Entry entry in steppingOrder)
        {
            PinballGame ball = entry.Ball;
            if (!IsMoving(ball))
                continue;
            ball.Step(dt);
            if (IsMoving(ball))
                lead ??= ball;
        }
        Finished = lead == null;
        if (lead != null && !IsMoving(Lead))
            Lead = lead;
    }

    public void Commit(DrawSession session)
    {
        foreach (Entry entry in balls)
            session.ClaimGift(entry.Gift);
    }

    public RoundData Snapshot(double blend)
    {
        var active = new List<RoundBall>();
        for (int slot = 0; slot < balls.Length; slot++)
        {
            Entry entry = balls[slot];
            PinballGame ball = entry.Ball;
            if (!IsMoving(ball))
                continue;
            V2 position = ball.PreviousPosition + (ball.Position - ball.PreviousPosition) * blend;
            double height = ball.PreviousHeight + (ball.BallHeight - ball.PreviousHeight) * blend;
            active.Add(new RoundBall(entry.Player, slot, new PointData(position.X, position.Depth), height, ball.State == BallState.Rail));
        }
        if (claimSnapshot.Length != claims.Count)
            claimSnapshot = claims.ToArray();
        return new RoundData(active.ToArray(), claimSnapshot, Finished);
    }

    private static bool IsMoving(PinballGame ball) => ball.State is not (BallState.Ready or BallState.Finished);

    private bool CanTake(int player, int gift)
    {
        if (gift == player || !available.Contains(gift))
            return false;
        // Each player excludes a different number. Only the final unassigned player can be left without a choice.
        return pending.Count != 2 || available.Count != 2
            || available.Any(other => other != gift && (other == player || !pending.Contains(other)));
    }

    private void Claim(Entry entry, int gift)
    {
        available.Remove(gift);
        pending.Remove(entry.Player);
        entry.Gift = gift;
        claims.Add(new RoundClaim(entry.Player, gift));
    }

    private sealed record Entry(int Player, PinballGame Ball)
    {
        public int Gift { get; set; }
    }
}

internal readonly record struct RoundBall(int Player, int Slot, PointData Position, double Height, bool OnRail);
internal readonly record struct RoundClaim(int Player, int Gift);
internal sealed record RoundData(RoundBall[] Balls, RoundClaim[] Results, bool Complete);
