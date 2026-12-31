using System;

namespace GiftPinball
{
    internal enum RailOutcome { Moving, Exited, Returned }

    internal sealed class LaunchRail
    {
        public const double Stroke = 1.32;
        public const double ExitDepth = 11.84 + PinballGame.BackExtension;
        private const double Stiffness = 1480;
        private const double RollingResistance = .54;
        private const int PathSamples = 256;
        private static readonly double[] ArcLengths = MeasurePath();
        private double distance;
        private double compression;
        private bool engaged;

        public double Velocity { get; private set; }
        public double Depth { get; private set; } = PinballGame.LaunchStart;
        public double CompressedFraction => engaged ? Math.Max(0, compression - distance) / Stroke : 0;

        public void Load(double fraction)
        {
            distance = Velocity = 0;
            Depth = PinballGame.LaunchStart;
            compression = Stroke * PinballGame.Clamp(fraction, 0, 1);
            engaged = compression > 0;
        }

        public RailOutcome Step(double dt)
        {
            double spring = engaged ? Stiffness * Math.Max(0, compression - distance) : 0;
            double uphill = 9.8 + 4.1 * PinballGame.Clamp((Depth - (ExitDepth - 2.39)) / 2.39, 0, 1);
            double direction = Math.Abs(Velocity) > .0001 ? Math.Sign(Velocity) : Math.Sign(spring - uphill);
            double loss = RollingResistance * direction + .078 * Velocity + .014 * Velocity * Math.Abs(Velocity);
            double nextVelocity = Velocity + (spring - uphill - loss) * dt;
            distance += (Velocity + nextVelocity) * .5 * dt;
            Velocity = nextVelocity;

            if (engaged && (distance >= compression || Velocity < 0))
                engaged = false;

            if (distance >= ArcLengths[PathSamples] && Velocity > 0)
            {
                Depth = ExitDepth;
                return RailOutcome.Exited;
            }

            if (distance <= 0 && Velocity < 0)
            {
                Depth = PinballGame.LaunchStart;
                distance = 0;
                return RailOutcome.Returned;
            }

            Depth = DepthAtDistance(distance);
            return RailOutcome.Moving;
        }

        private static double[] MeasurePath()
        {
            var lengths = new double[PathSamples + 1];
            double oldDepth = PinballGame.LaunchStart;
            double oldX = PinballGame.LaunchPathX(oldDepth);
            for (int index = 1; index <= PathSamples; index++)
            {
                double depth = SampleDepth(index);
                double x = PinballGame.LaunchPathX(depth);
                double dx = x - oldX;
                double dz = depth - oldDepth;
                lengths[index] = lengths[index - 1] + Math.Sqrt(dx * dx + dz * dz);
                oldDepth = depth;
                oldX = x;
            }
            return lengths;
        }

        private static double DepthAtDistance(double length)
        {
            int index = Array.BinarySearch(ArcLengths, length);
            if (index >= 0)
                return SampleDepth(index);
            int next = Math.Max(1, Math.Min(PathSamples, ~index));
            double fraction = (length - ArcLengths[next - 1]) / (ArcLengths[next] - ArcLengths[next - 1]);
            return SampleDepth(next - 1 + PinballGame.Clamp(fraction, 0, 1));
        }

        private static double SampleDepth(double sample)
            => PinballGame.LaunchStart + (ExitDepth - PinballGame.LaunchStart) * sample / PathSamples;
    }
}

