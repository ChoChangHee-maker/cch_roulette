using System;
using System.Collections.Generic;
using System.Linq;

namespace GiftPinball
{
    internal sealed class BoardLayout
    {
        public const double LaneStart = 2.58;
        public const double ReturnDepth = 1.92;
        public const double ClaimDepth = 1.18;
        public const double CupDepth = .63;
        public const double CupRadius = .55;
        public const double ReturnRadius = .76;
        public const double PortalRadius = .54;
        public const double PadRadius = .51;
        public const double RotorRadius = .78;
        public const double MagnetRadius = .69;
        public const double RailRadius = .127;

        public BoardLayout(IEnumerable<int> gifts, int boardSeed, int deviceSeed)
        {
            Numbers = gifts.ToArray();
            if (Numbers.Length == 0)
                throw new ArgumentException("At least one numbered pocket is required.", nameof(gifts));
            var order = new Random(boardSeed);
            for (int index = Numbers.Length - 1; index > 0; index--)
            {
                int other = order.Next(index + 1);
                int number = Numbers[index];
                Numbers[index] = Numbers[other];
                Numbers[other] = number;
            }

            double width = 13.8 + Numbers.Length * 2.26;
            Side = 1.20 + (width - 9.59) * .5;
            Left = -4.19 - Side;
            Right = 4.24 + Side;
            Separator = 3.00 + Side;
            LanePitch = (Separator - Left) / Numbers.Length;
            LaunchX = 3.67 + Side;
            GateHinge = new V2(2.35 + Side, 11.15 + PinballGame.BackExtension);
            GateTip = new V2(3.24 + Side, 12.76 + PinballGame.BackExtension);

            var rails = new List<V2[]>();
            var bumpers = new List<Bumper>();
            var boost = new List<V2>();
            var aims = new List<V2>();
            var rotors = new List<V2>();
            var magnets = new List<V2>();
            var polarities = new List<double>();
            var slings = new List<V2[]>();
            var random = new Random(deviceSeed);
            int sectors = Math.Max(6, Math.Min(36, (int)Math.Round((Separator - Left) / 2.62)));
            double sectorWidth = (Separator - Left) / sectors;
            double middle = (Left + Separator) * .5;
            var centers = new List<V2>();
            var types = new List<int>();
            for (int row = 0; row < 8; row++)
            {
                int bypass = random.Next(sectors);
                for (int col = 0; col < sectors; col++)
                {
                    if (col == bypass || (row > 0 && random.NextDouble() < .08))
                        continue;
                    double x = Left + sectorWidth * (col + .5 + (random.NextDouble() - .5) * .21);
                    double depth = 4.42 + 2.12 * row + (random.NextDouble() - .5) * .46;
                    centers.Add(new V2(x, depth));
                    types.Add((row * 3 + col) % 8);
                }
            }

            // Every finished board has each kind of device, with empty cells for alternate routes.
            int[] firstSet = { 4, 1, 3, 0, 5, 2, 6, 7 };
            for (int index = 0; index < firstSet.Length && index < types.Count; index++)
                types[index] = firstSet[index];
            for (int index = types.Count - 1; index > 0; index--)
            {
                int other = random.Next(index + 1);
                int type = types[index];
                types[index] = types[other];
                types[other] = type;
            }

            int portalIndex = centers.FindIndex(center => center.Depth > 7.1 && center.Depth < 11.0
                && Math.Abs(center.X - middle) > Math.Min(sectorWidth * .8, 2.6));
            if (portalIndex < 0)
                portalIndex = centers.Count - 1;
            SidePortal = centers[portalIndex];
            int exitIndex = centers.FindIndex(center => center.Depth > 14.5 && (center.X - middle) * (SidePortal.X - middle) < 0);
            if (exitIndex < 0)
                exitIndex = Enumerable.Range(0, centers.Count).Where(index => index != portalIndex)
                    .OrderByDescending(index => centers[index].Depth).First();
            SidePortalExit = centers[exitIndex];

            int[] guaranteed = Enumerable.Range(0, centers.Count)
                .Where(index => index != portalIndex && index != exitIndex)
                .OrderBy(index => random.Next()).Take(firstSet.Length).ToArray();
            for (int index = 0; index < guaranteed.Length; index++)
                types[guaranteed[index]] = firstSet[index];

            for (int index = 0; index < centers.Count; index++)
            {
                if (index == portalIndex || index == exitIndex)
                    continue;
                V2 c = centers[index];
                double angle = (random.NextDouble() - .5) * 1.10;
                V2 direction = new V2(Math.Cos(angle), Math.Sin(angle));
                switch (types[index])
                {
                    case 0:
                    case 1:
                        double reach = Math.Min(sectorWidth * .36, .88 + random.NextDouble() * .68);
                        rails.Add(new[] { c - direction * reach, c + direction.Perpendicular * .13, c + direction * reach });
                        break;
                    case 2:
                        bumpers.Add(new Bumper(c.X, c.Depth, .32 + random.NextDouble() * .13));
                        bumpers.Add(new Bumper(c.X + direction.X * .84, c.Depth + direction.Depth * .84, .17));
                        break;
                    case 3:
                        boost.Add(c);
                        aims.Add(new V2(Math.Sin(angle * 1.4), -Math.Cos(angle * 1.4)));
                        break;
                    case 4 when rotors.Count < 14:
                        rotors.Add(c);
                        break;
                    case 6:
                        magnets.Add(c);
                        polarities.Add(random.Next(2) == 0 ? -1 : 1);
                        break;
                    case 7:
                        for (int peg = -1; peg <= 1; peg++)
                        {
                            V2 p = c + direction * (peg * .51) + direction.Perpendicular * (peg == 0 ? .28 : -.18);
                            bumpers.Add(new Bumper(p.X, p.Depth, .148 + random.NextDouble() * .036));
                        }
                        break;
                    default:
                        slings.Add(new[] { c - direction * .68, c + direction * .68, c + direction.Perpendicular * (.48 * (random.Next(2) == 0 ? -1 : 1)) });
                        break;
                }
            }

            if (rotors.Count == 0)
                rotors.Add(new V2(middle, 14.0));
            if (boost.Count == 0)
            {
                boost.Add(new V2(middle + 1.65, 14.4));
                aims.Add(new V2(-.33, -.944));
            }

            Rails = rails.ToArray();
            Bumpers = bumpers.ToArray();
            BoostPads = boost.ToArray();
            BoostAims = aims.ToArray();
            Rotors = rotors.ToArray();
            Magnets = magnets.ToArray();
            MagnetPolarity = polarities.ToArray();
            Slingshots = slings.ToArray();
        }

        public int[] Numbers { get; }
        public double Side { get; }
        public double Left { get; }
        public double Right { get; }
        public double Separator { get; }
        public double LaunchX { get; }
        public double LanePitch { get; }
        public V2 GateHinge { get; }
        public V2 GateTip { get; }
        public V2 SidePortal { get; }
        public V2 SidePortalExit { get; }
        public V2[][] Rails { get; }
        public Bumper[] Bumpers { get; }
        public V2[] BoostPads { get; }
        public V2[] BoostAims { get; }
        public V2[] Rotors { get; }
        public V2[] Magnets { get; }
        public double[] MagnetPolarity { get; }
        public V2[][] Slingshots { get; }

        public double BoundaryX(int index) => Left + index * LanePitch;
        public V2 Cup(int index) => new V2(BoundaryX(index) + LanePitch * .5, CupDepth);
        public V2 ReturnMouth(int index) => new V2(Cup(index).X, ReturnDepth);
        public int LaneAt(double x) => Math.Min(Numbers.Length - 1, Math.Max(0, (int)((x - Left) / LanePitch)));
        public double LaunchPath(double depth) => PinballGame.LaunchPathX(depth) + Side - 1.20;
    }
}
