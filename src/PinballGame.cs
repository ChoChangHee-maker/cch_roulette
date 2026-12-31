using System;
using System.Collections.Generic;

namespace GiftPinball
{
    internal readonly struct V2
    {
        public V2(double x, double depth) { X = x; Depth = depth; }
        public double X { get; }
        public double Depth { get; }
        public double LengthSquared => X * X + Depth * Depth;
        public double Length => Math.Sqrt(LengthSquared);
        public V2 Perpendicular => new V2(-Depth, X);
        public static V2 operator +(V2 a, V2 b) => new V2(a.X + b.X, a.Depth + b.Depth);
        public static V2 operator -(V2 a, V2 b) => new V2(a.X - b.X, a.Depth - b.Depth);
        public static V2 operator *(V2 a, double factor) => new V2(a.X * factor, a.Depth * factor);
        public static double Dot(V2 a, V2 b) => a.X * b.X + a.Depth * b.Depth;
    }

    internal readonly struct Bumper
    {
        public Bumper(double x, double depth, double radius)
        {
            Center = new V2(x, depth);
            Radius = radius;
        }

        public V2 Center { get; }
        public double Radius { get; }
        public bool IsPost => Radius < .3;
    }

    internal enum BallState { Ready, Rail, Playing, Warping, Draining, Finished }

    internal sealed class PinballGame
    {
        public const double BallRadius = .195;
        public const double LaunchStart = 1.03;
        public const double BackExtension = 8.25;
        public const double BendStart = 10.5 + BackExtension;
        public const double BendEnd = 12.34 + BackExtension;
        public const double FieldTop = 12.78 + BackExtension;
        public const double WarpLength = .52;
        private const double FloorHeight = BallRadius + .13;
        private const double MaximumSpeed = 35;
        private const double StallDelay = 1.15;
        private const double StallRadius = .232;
        private const double UnstickLiftTime = .14;
        private const double ObstacleClearance = .57;

        private readonly Random random;
        private readonly LaunchRail launchRail = new LaunchRail();
        private Capsule[] colliders, padTriggers, magnetTriggers, dividers;
        private Capsule sidePortalTrigger;
        private bool[] allowed, usedPads, usedMagnets;
        private double[] rotorSpeeds;
        private int[] openLanes;
        private V2 velocity, cupStart, warpStart, warpIn, warpOut, warpAim;
        private double rollSeconds, drainTime, hopHeight, verticalSpeed, spin, warpTime, warpSpeed;
        private int returnCount;
        private double deflectTime, deflectSign;
        private bool wormholeUsed, assistedReturn;
        private V2 stallOrigin, unstickVelocity;
        private double stalledFor, unstickLiftLeft, unstickStartHeight, unstickCooldown;
        private int unstickCount;
        private bool unstickAir;

        private bool OverObstacles => unstickAir && hopHeight >= ObstacleClearance;

        public PinballGame(Random random) : this(random, new BoardLayout(new[] { 1, 2, 3, 4 }, 42, 31)) { }

        public PinballGame(Random random, BoardLayout board)
        {
            this.random = random;
            SetBoard(board);
        }

        public PinballGame(Random random, PinballGame template)
        {
            this.random = random;
            Board = template.Board;
            colliders = template.colliders;
            dividers = template.dividers;
            sidePortalTrigger = template.sidePortalTrigger;
            padTriggers = template.padTriggers;
            magnetTriggers = template.magnetTriggers;
            InitializeBall();
        }

        public BoardLayout Board { get; private set; }
        public BallState State { get; private set; }
        public V2 Position { get; private set; }
        public V2 PreviousPosition { get; private set; }
        public V2 Direction { get; private set; }
        public double Speed { get; private set; }
        public double Spin => spin;
        public double[] RotorAngles { get; private set; }
        public int CapturedLane { get; private set; } = -1;
        public int? CapturedGift => CapturedLane < 0 ? (int?)null : Board.Numbers[CapturedLane];
        public double PullOnRelease => State == BallState.Rail ? launchRail.CompressedFraction : 0;
        public bool RollingBack => State == BallState.Rail && launchRail.Velocity < 0;
        public double GateOpening => State == BallState.Rail
            ? Ease(Clamp((Position.Depth - (Board.GateHinge.Depth - .15)) / .45, 0, 1)) : 0;
        public double PreviousHeight { get; private set; }
        public double BallHeight => State == BallState.Draining ? FloorHeight - .61 * Ease(drainTime)
            : State == BallState.Warping ? FloorHeight - .72 * (1 - Math.Abs(2 * warpTime / WarpLength - 1))
            : FloorHeight + hopHeight;
        public event Action<PinballImpact> Impact;
        public event Action RailReturned;
        public event Action<int> GiftEntered;
        public Predicate<int> CanEnterGift { get; set; }

        public void SetBoard(BoardLayout board)
        {
            Board = board;
            colliders = CreateColliders();
            dividers = new Capsule[board.Numbers.Length - 1];
            for (int index = 0; index < dividers.Length; index++)
            {
                double x = board.BoundaryX(index + 1);
                dividers[index] = new Capsule(new V2(x, .30), new V2(x, BoardLayout.LaneStart),
                    .067, Surface.Rail, ContactKind.Rail);
            }
            sidePortalTrigger = MakeTrigger(board.SidePortal, BoardLayout.PortalRadius * .72);
            padTriggers = new Capsule[board.BoostPads.Length];
            for (int index = 0; index < padTriggers.Length; index++)
                padTriggers[index] = MakeTrigger(board.BoostPads[index], BoardLayout.PadRadius);
            magnetTriggers = new Capsule[board.Magnets.Length];
            for (int index = 0; index < magnetTriggers.Length; index++)
                magnetTriggers[index] = MakeTrigger(board.Magnets[index], BoardLayout.MagnetRadius);
            InitializeBall();
        }

        private void InitializeBall()
        {
            usedPads = new bool[padTriggers.Length];
            usedMagnets = new bool[magnetTriggers.Length];
            RotorAngles = new double[Board.Rotors.Length];
            rotorSpeeds = new double[RotorAngles.Length];
            ConfigureTurn(Board.Numbers);
            Reset();
        }

        public void ConfigureTurn(IEnumerable<int> gifts)
        {
            var numbers = new HashSet<int>(gifts);
            allowed = new bool[Board.Numbers.Length];
            var lanes = new List<int>();
            for (int index = 0; index < allowed.Length; index++)
            {
                allowed[index] = numbers.Contains(Board.Numbers[index]);
                if (allowed[index])
                    lanes.Add(index);
            }
            openLanes = lanes.ToArray();
        }

        public void Reset()
        {
            Position = PreviousPosition = new V2(Board.LaunchX, LaunchStart);
            Direction = velocity = new V2();
            PreviousHeight = FloorHeight;
            rollSeconds = drainTime = Speed = spin = hopHeight = verticalSpeed = warpTime = 0;
            wormholeUsed = assistedReturn = false;
            returnCount = 0;
            CapturedLane = -1;
            Array.Clear(usedPads, 0, usedPads.Length);
            Array.Clear(usedMagnets, 0, usedMagnets.Length);
            deflectTime = deflectSign = 0;
            unstickCount = 0;
            unstickAir = false;
            unstickLiftLeft = unstickCooldown = 0;
            ResetStallOrigin();
            for (int index = 0; index < RotorAngles.Length; index++)
            {
                RotorAngles[index] = -.54 + index * 1.12;
                rotorSpeeds[index] = index % 2 == 0 ? .64 : -.64;
            }
            State = BallState.Ready;
        }

        public void Launch(double power)
        {
            if (State != BallState.Ready || openLanes.Length == 0)
                return;
            launchRail.Load(power);
            State = BallState.Rail;
            Impact?.Invoke(new PinballImpact(Position, new V2(0, 1), 1.5 + 11 * power, ContactKind.Spring));
        }

        public void Step(double dt)
        {
            PreviousPosition = Position;
            PreviousHeight = BallHeight;
            switch (State)
            {
                case BallState.Rail: StepRail(dt); break;
                case BallState.Playing: UpdateRotors(dt); StepField(dt); break;
                case BallState.Warping: UpdateRotors(dt); StepWarp(dt); break;
                case BallState.Draining: StepDrain(dt); break;
            }

            V2 displacement = Position - PreviousPosition;
            double distance = displacement.Length;
            Speed = distance / dt;
            if (distance > .00001)
                Direction = displacement * (1 / distance);

            Surface floor = FloorAt(Position, State);
            double response = hopHeight > 0 ? floor.AngularDamping * .15 : 8.4 - floor.AngularDamping * 4;
            spin += (Speed / BallRadius - spin) * Math.Min(1, response * dt);
            spin *= 1 / (1 + floor.AngularDamping * dt);
        }

        public static double LaunchPathX(double depth)
        {
            double bend = Clamp((depth - BendStart) / (BendEnd - BendStart), 0, 1);
            return 4.87 - 2.44 * bend * bend;
        }

        private void StepRail(double dt)
        {
            RailOutcome outcome = launchRail.Step(dt);
            double depth = launchRail.Depth;
            Position = new V2(Board.LaunchPath(depth), depth);
            double lip = Clamp((depth - (LaunchRail.ExitDepth - .94)) / .94, 0, 1);
            hopHeight = lip * lip * .11;
            if (outcome == RailOutcome.Returned)
            {
                double landing = Math.Abs(launchRail.Velocity);
                Reset();
                Impact?.Invoke(new PinballImpact(Position, new V2(0, 1), .8 + landing * .15, ContactKind.Landing));
                RailReturned?.Invoke();
            }
            else if (outcome == RailOutcome.Exited)
            {
                double speed = launchRail.Velocity;
                double angle = .105 + random.NextDouble() * .34;
                double push = speed * .84;
                velocity = new V2(-Math.Cos(angle) * push, -Math.Sin(angle) * push);
                verticalSpeed = .69 + speed * .032;
                State = BallState.Playing;
                ResetStallOrigin();
            }
        }

        private void StepField(double dt)
        {
            rollSeconds += dt;
            if (unstickLiftLeft > 0)
            {
                RaiseStalledBall(dt);
                return;
            }
            double assist = Clamp((rollSeconds - 11.4) / 8, 0, 1);
            Surface floor = FloorAt(Position, State);
            double gravity = 9.7 + assist * 7.9;
            double damping = (floor.LinearDamping + floor.Friction * .22) * (hopHeight > 0 ? .11 : 1);
            velocity = (velocity + new V2(0, -gravity * dt)) * (1 / (1 + (damping + assist * .13) * dt));
            if (deflectTime > 0)
            {
                double radians = deflectSign * 2.85 * dt;
                double cosine = Math.Cos(radians), sine = Math.Sin(radians);
                velocity = new V2(velocity.X * cosine - velocity.Depth * sine,
                                  velocity.X * sine + velocity.Depth * cosine);
                deflectTime = Math.Max(0, deflectTime - dt);
            }
            if (velocity.LengthSquared > MaximumSpeed * MaximumSpeed)
                velocity *= MaximumSpeed / velocity.Length;
            UpdateHop(dt, floor);
            SweepField(dt, assist);
            if (State != BallState.Playing)
                return;
            if (hopHeight <= 0)
                unstickAir = false;
            WatchForStall(dt);
            if (State == BallState.Playing && rollSeconds > 25.5 && unstickCooldown <= 0)
                EnterReturn(Board.LaneAt(Position.X), true);
        }

        private void WatchForStall(double dt)
        {
            if (unstickCooldown > 0)
            {
                unstickCooldown = Math.Max(0, unstickCooldown - dt);
                ResetStallOrigin();
                return;
            }

            if ((Position - stallOrigin).LengthSquared > StallRadius * StallRadius)
            {
                ResetStallOrigin();
                return;
            }

            stalledFor += dt;
            if (stalledFor < StallDelay)
                return;

            if (unstickCount >= 3)
            {
                EnterReturn(Board.LaneAt(Position.X), true);
                ResetStallOrigin();
                return;
            }

            double center = (Board.Left + Board.Separator) * .5;
            double lateral = Clamp((center - Position.X) * .46, -6.2, 6.2);
            if (Math.Abs(lateral) < .8)
                lateral = unstickCount % 2 == 0 ? 1.45 : -1.45;
            double room = FieldTop - Position.Depth - .42;
            double upward = Clamp(3.1 + room * 1.85, 3.1, 12.7);

            unstickVelocity = new V2(lateral, upward);
            unstickCount++;
            unstickLiftLeft = UnstickLiftTime;
            unstickStartHeight = hopHeight;
            unstickCooldown = 1.24;
            unstickAir = true;
            velocity = new V2();
            verticalSpeed = deflectTime = 0;
            ResetStallOrigin();
            Impact?.Invoke(new PinballImpact(Position, new V2(0, 1), 12.5, ContactKind.Unstick));
        }

        private void RaiseStalledBall(double dt)
        {
            unstickLiftLeft = Math.Max(0, unstickLiftLeft - dt);
            double progress = Ease(1 - unstickLiftLeft / UnstickLiftTime);
            hopHeight = unstickStartHeight + (.76 - unstickStartHeight) * progress;
            if (unstickLiftLeft <= 0)
            {
                velocity = unstickVelocity;
                verticalSpeed = 2.95;
            }
        }

        private void ResetStallOrigin()
        {
            stallOrigin = Position;
            stalledFor = 0;
        }

        private void UpdateHop(double dt, Surface floor)
        {
            if (hopHeight <= 0 && verticalSpeed <= 0)
                return;
            verticalSpeed -= 15.7 * dt;
            hopHeight += verticalSpeed * dt;
            if (hopHeight >= 0)
                return;
            double landing = -verticalSpeed;
            hopHeight = 0;
            verticalSpeed = landing > 1.15 ? landing * floor.Restitution : 0;
            if (landing >= 1.15)
                Impact?.Invoke(new PinballImpact(Position, new V2(0, 1), landing * 2, ContactKind.Landing));
        }

        private static Capsule MakeTrigger(V2 center, double radius)
            => new Capsule(center, center, radius, Surface.Lacquer, ContactKind.Cabinet);

        private void UpdateRotors(double dt)
        {
            double friction = 1 - Math.Exp(-dt * .91);
            for (int index = 0; index < RotorAngles.Length; index++)
            {
                double idle = index % 2 == 0 ? .64 : -.64;
                rotorSpeeds[index] += (idle - rotorSpeeds[index]) * friction;
                RotorAngles[index] = (RotorAngles[index] + rotorSpeeds[index] * dt) % (2 * Math.PI);
            }
        }

        private bool FindDevice(V2 travel, double obstruction, out double fraction, out int device)
        {
            fraction = obstruction;
            device = -2;
            if (!assistedReturn && !wormholeUsed && sidePortalTrigger.Sweep(Position, travel, 0, out SweepContact portal)
                && portal.Time < fraction)
            {
                fraction = portal.Time;
                device = -1;
            }

            for (int index = 0; index < padTriggers.Length; index++)
            {
                if (usedPads[index] || !padTriggers[index].Sweep(Position, travel, 0, out SweepContact pad) || pad.Time >= fraction)
                    continue;
                fraction = pad.Time;
                device = index;
            }
            for (int index = 0; index < magnetTriggers.Length; index++)
            {
                if (usedMagnets[index] || !magnetTriggers[index].Sweep(Position, travel, 0, out SweepContact magnet)
                    || magnet.Time >= fraction)
                    continue;
                fraction = magnet.Time;
                device = padTriggers.Length + index;
            }
            return device != -2;
        }

        private void EnterSidePortal()
        {
            wormholeUsed = true;
            StartWarp(Board.SidePortal, Board.SidePortalExit, new V2(.23, -.973), Clamp(velocity.Length * .74, 6, 13.5), false);
        }

        private void EnterReturn(int lane, bool emergency)
        {
            returnCount++;
            int[] exits = CanEnterGift == null ? openLanes : Array.FindAll(openLanes, IsOpen);
            // The first return travels through the full board again. Later returns re-enter an open approach.
            assistedReturn = emergency || returnCount > 1 || exits.Length == 1;
            int exitLane = exits[random.Next(exits.Length)];
            double x = Board.Cup(exitLane).X;
            V2 mouth = emergency ? Position : Board.ReturnMouth(lane);
            V2 destination = assistedReturn ? new V2(x, BoardLayout.ReturnDepth + .40)
                : new V2(x, 6.48 + random.NextDouble() * 1.65);
            double sway = assistedReturn ? 0 : (random.NextDouble() - .5) * .96;
            var aim = new V2(sway, -Math.Sqrt(1 - sway * sway));
            rollSeconds = Math.Min(rollSeconds, 14);
            StartWarp(mouth, destination, aim, assistedReturn ? 7.4 : 9.2, true);
        }

        private void StartWarp(V2 entrance, V2 exit, V2 aim, double speed, bool returning)
        {
            warpTime = 0;
            warpSpeed = speed;
            warpStart = Position;
            warpIn = entrance;
            warpOut = exit;
            warpAim = aim;
            State = BallState.Warping;
            Impact?.Invoke(new PinballImpact(entrance, new V2(0, 1), 10.3,
                returning ? ContactKind.ReturnPortal : ContactKind.PortalIn));
        }

        private void StepWarp(double dt)
        {
            double before = warpTime;
            warpTime = Math.Min(WarpLength, warpTime + dt);
            if (warpTime < WarpLength * .5)
            {
                Position = warpStart + (warpIn - warpStart) * Ease(warpTime / (WarpLength * .5));
                return;
            }
            if (before < WarpLength * .5)
            {
                PreviousPosition = warpOut;
                Impact?.Invoke(new PinballImpact(warpOut, warpAim, 13.5, ContactKind.PortalOut));
            }

            Position = warpOut + warpAim * (.27 * Ease((warpTime / WarpLength - .5) * 2));
            if (warpTime < WarpLength)
                return;

            ResetStallOrigin();
            unstickAir = false;
            velocity = warpAim * warpSpeed;
            hopHeight = .039;
            verticalSpeed = .74;
            State = BallState.Playing;
        }

        private void Boost(int index)
        {
            usedPads[index] = true;
            V2 aim = Board.BoostAims[index];
            velocity = velocity * .46 + aim * (10.8 + Math.Min(10, velocity.Length * .47));
            verticalSpeed = Math.Max(verticalSpeed, 1.04);
            Impact?.Invoke(new PinballImpact(Board.BoostPads[index], aim, 10, ContactKind.Booster));
        }

        private void Deflect(int index)
        {
            usedMagnets[index] = true;
            deflectSign = Board.MagnetPolarity[index];
            deflectTime = .26;
            velocity += new V2(2.75 * deflectSign, -.56);
            Impact?.Invoke(new PinballImpact(Board.Magnets[index], new V2(deflectSign, 0), 8.6, ContactKind.Magnet));
        }
        private void SweepField(double time, double assist)
        {
            const double skin = .0003;
            for (int collision = 0; time > .0000001 && collision < 6; collision++)
            {
                V2 travel = velocity * time;
                bool hit = FindHit(travel, out Capsule collider, out SweepContact contact, out int rotor);
                double end = contact.Time;
                int lane = -1;
                bool claimed = false;

                if (Crossing(travel, BoardLayout.ReturnDepth, out double approach, out int approachLane)
                    && !IsOpen(approachLane) && approach < end)
                {
                    end = approach;
                    lane = approachLane;
                }
                if (Crossing(travel, BoardLayout.ClaimDepth, out double claim, out int claimLane) && claim < end)
                {
                    end = claim;
                    lane = claimLane;
                    claimed = IsOpen(claimLane);
                }
                if (!OverObstacles && FindDevice(travel, end, out double trigger, out int device))
                {
                    Position += travel * trigger;
                    if (device < 0)
                    {
                        EnterSidePortal();
                        return;
                    }
                    if (device < padTriggers.Length)
                        Boost(device);
                    else
                        Deflect(device - padTriggers.Length);
                    time *= 1 - trigger;
                    continue;
                }

                if (lane >= 0)
                {
                    Position += travel * end;
                    if (claimed)
                        BeginDrain(lane);
                    else
                        EnterReturn(lane, false);
                    return;
                }

                if (!hit)
                {
                    Position += travel;
                    return;
                }
                Position += travel * contact.Time + contact.Normal * (contact.Penetration + skin);
                time *= 1 - contact.Time;
                ResolveHit(collider, contact.Normal, assist, rotor);
                if (contact.Time < .00001)
                    time = Math.Max(0, time - .00001);
            }
        }

        private bool Crossing(V2 travel, double depth, out double fraction, out int lane)
        {
            fraction = 0;
            lane = -1;
            if (travel.Depth >= 0 || Position.Depth + travel.Depth > depth)
                return false;
            fraction = Clamp((depth - Position.Depth) / travel.Depth, 0, 1);
            double x = (Position + travel * fraction).X;
            if (x < Board.Left || x > Board.Separator)
                return false;
            lane = Board.LaneAt(x);
            return true;
        }

        private bool FindHit(V2 travel, out Capsule surface, out SweepContact contact, out int rotor)
        {
            surface = default;
            contact = new SweepContact(double.PositiveInfinity, new V2(), 0);
            rotor = -1;
            bool overhead = OverObstacles;
            foreach (Capsule candidate in colliders)
            {
                if (!overhead || candidate.Kind == ContactKind.Cabinet || candidate.Kind == ContactKind.ChannelWall ||
                    candidate.Kind == ContactKind.Gate)
                    FindEarlier(candidate, travel, ref surface, ref contact);
            }

            if (overhead)
                return !double.IsPositiveInfinity(contact.Time);

            if (Position.Depth + Math.Min(0, travel.Depth) < BoardLayout.LaneStart + .37)
            {
                int lane = Board.LaneAt(Position.X);
                for (int index = Math.Max(0, lane - 1); index <= Math.Min(dividers.Length - 1, lane + 1); index++)
                    FindEarlier(dividers[index], travel, ref surface, ref contact);
            }

            for (int index = 0; index < RotorAngles.Length; index++)
            {
                var axis = new V2(Math.Cos(RotorAngles[index]), Math.Sin(RotorAngles[index])) * BoardLayout.RotorRadius;
                V2 center = Board.Rotors[index];
                var arm = new Capsule(center - axis, center + axis, .106, Surface.Rotor, ContactKind.Spinner);
                if (FindEarlier(arm, travel, ref surface, ref contact))
                    rotor = index;
            }
            return !double.IsPositiveInfinity(contact.Time);
        }

        private bool FindEarlier(Capsule candidate, V2 travel, ref Capsule surface, ref SweepContact contact)
        {
            if (!candidate.Sweep(Position, travel, BallRadius, out SweepContact next) || next.Time >= contact.Time)
                return false;
            surface = candidate;
            contact = next;
            return true;
        }

        private void ResolveHit(Capsule collider, V2 normal, double assist, int rotor)
        {
            Surface material = collider.Material;
            V2 lever = rotor >= 0 ? (Position - Board.Rotors[rotor]).Perpendicular : new V2();
            double surfaceSpeed = rotor >= 0 ? V2.Dot(lever, normal) * rotorSpeeds[rotor] : 0;
            double incoming = surfaceSpeed - V2.Dot(velocity, normal);
            if (incoming <= 0)
                return;

            double bounce = incoming > .56 ? material.Restitution : 0;
            double impulse = (1 + bounce) * incoming + material.Kick * Clamp((incoming - .75) / 2, 0, 1) * (1 - assist);
            V2 tangent = normal.Perpendicular;
            double lateral = V2.Dot(velocity, tangent);
            double slip = Math.Sign(lateral) * Math.Min(Math.Abs(lateral), material.Friction * impulse * .37);
            velocity += normal * impulse - tangent * slip;
            if (rotor >= 0)
                rotorSpeeds[rotor] = Clamp(rotorSpeeds[rotor] - V2.Dot(lever, normal) * impulse * .42, -8.5, 8.5);
            velocity *= 1 / (1 + material.LinearDamping * .028);
            spin *= 1 - material.AngularDamping * Math.Min(.2, impulse / 145);
            if (impulse < .72)
                return;
            if (impulse > 9 && (collider.Kind == ContactKind.Bumper || collider.Kind == ContactKind.Slingshot))
                verticalSpeed = Math.Max(verticalSpeed, Math.Min(1.85, impulse * .085));
            Impact?.Invoke(new PinballImpact(Position - normal * BallRadius, normal, impulse, collider.Kind, collider.Bumper));
        }

        private bool IsOpen(int lane) => allowed[lane] && (CanEnterGift == null || CanEnterGift(Board.Numbers[lane]));

        private void BeginDrain(int lane)
        {
            CapturedLane = lane;
            cupStart = Position;
            drainTime = hopHeight = verticalSpeed = 0;
            State = BallState.Draining;
            GiftEntered?.Invoke(Board.Numbers[lane]);
        }

        private void StepDrain(double dt)
        {
            drainTime = Math.Min(1, drainTime + dt * 2.5);
            Position = cupStart + (Board.Cup(CapturedLane) - cupStart) * Ease(drainTime);
            if (drainTime < 1)
                return;
            State = BallState.Finished;
            Impact?.Invoke(new PinballImpact(Position, new V2(0, 1), 12, ContactKind.Capture));
        }

        private static Surface FloorAt(V2 point, BallState state)
        {
            if (state == BallState.Rail)
                return Surface.Steel;
            return point.Depth < BoardLayout.LaneStart ? Surface.Felt : Surface.Lacquer;
        }

        private Capsule[] CreateColliders()
        {
            var result = new List<Capsule>();
            void Wall(V2 a, V2 b) => result.Add(new Capsule(a, b, .05, Surface.Cabinet, ContactKind.Cabinet));
            void Channel(V2 a, V2 b) => result.Add(new Capsule(a, b, .115, Surface.Rail, ContactKind.ChannelWall));

            Wall(new V2(Board.Left, .25), new V2(Board.Left, 12.18 + BackExtension));
            Wall(new V2(Board.Left, 12.18 + BackExtension), new V2(Board.Left + .58, FieldTop));
            Wall(new V2(Board.Left + .58, FieldTop), new V2(Board.Right - .55, FieldTop));
            Wall(new V2(Board.Right - .55, FieldTop), new V2(Board.Right, 12.17 + BackExtension));
            Wall(new V2(Board.Right, 12.17 + BackExtension), new V2(Board.Right, .25));
            Wall(new V2(Board.Left, .25), new V2(Board.Right, .25));

            Channel(new V2(Board.Separator, .27), new V2(Board.Separator, 10.29 + BackExtension));
            Channel(new V2(Board.Separator, 10.29 + BackExtension), new V2(2.82 + Board.Side, 10.79 + BackExtension));
            Channel(new V2(2.82 + Board.Side, 10.79 + BackExtension), Board.GateHinge);
            result.Add(new Capsule(Board.GateHinge, Board.GateTip, .084, Surface.Steel, ContactKind.Gate));

            foreach (V2[] path in Board.Rails)
            {
                for (int index = 1; index < path.Length; index++)
                    result.Add(new Capsule(path[index - 1], path[index], BoardLayout.RailRadius, Surface.Rail, ContactKind.Rail));
            }
            foreach (V2[] sling in Board.Slingshots)
            {
                for (int edge = 0; edge < sling.Length; edge++)
                    result.Add(new Capsule(sling[edge], sling[(edge + 1) % sling.Length], .093, Surface.Sling, ContactKind.Slingshot));
            }
            for (int index = 0; index < Board.Bumpers.Length; index++)
            {
                Bumper bumper = Board.Bumpers[index];
                result.Add(new Capsule(bumper.Center, bumper.Center, bumper.Radius,
                    bumper.IsPost ? Surface.Steel : Surface.Rubber, bumper.IsPost ? ContactKind.Post : ContactKind.Bumper, index));
            }
            return result.ToArray();
        }

        private static double Ease(double t) => t * t * (3 - 2 * t);
        public static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
    }
}
