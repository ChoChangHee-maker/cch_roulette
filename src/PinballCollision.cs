using System;

namespace GiftPinball
{
    internal enum ContactKind { Cabinet, Rail, Bumper, Post, Gate, Landing, Spring, PortalIn, PortalOut, Booster, Spinner, Slingshot, ReturnPortal, Capture, Magnet, Unstick, ChannelWall }

    internal readonly struct Surface
    {
        public Surface(double friction, double restitution, double linearDamping, double angularDamping, double kick = 0)
        {
            Friction = friction;
            Restitution = restitution;
            LinearDamping = linearDamping;
            AngularDamping = angularDamping;
            Kick = kick;
        }

        public double Friction { get; }
        public double Restitution { get; }
        public double LinearDamping { get; }
        public double AngularDamping { get; }
        public double Kick { get; }

        public static readonly Surface Lacquer = new Surface(.12, .31, .16, .24);
        public static readonly Surface Felt = new Surface(.42, .15, .46, .84);
        public static readonly Surface Steel = new Surface(.065, .86, .08, .12, .65);
        public static readonly Surface Cabinet = new Surface(.23, .77, .31, .45);
        public static readonly Surface Rail = new Surface(.14, .62, .22, .39);
        public static readonly Surface Rotor = new Surface(.09, .78, .15, .27, 1.1);
        public static readonly Surface Sling = new Surface(.22, .91, .17, .49, 5.3);
        public static readonly Surface Rubber = new Surface(.29, .82, .22, .55, 2.65);
    }

    internal readonly struct PinballImpact
    {
        public PinballImpact(V2 position, V2 normal, double impulse, ContactKind kind, int bumper = -1)
        {
            Position = position;
            Normal = normal;
            Impulse = impulse;
            Kind = kind;
            Bumper = bumper;
        }

        public V2 Position { get; }
        public V2 Normal { get; }
        public double Impulse { get; }
        public ContactKind Kind { get; }
        public int Bumper { get; }
    }

    internal readonly struct SweepContact
    {
        public SweepContact(double time, V2 normal, double penetration)
        {
            Time = time;
            Normal = normal;
            Penetration = penetration;
        }

        public double Time { get; }
        public V2 Normal { get; }
        public double Penetration { get; }
    }

    // A zero-length capsule is a circle. The ball is swept by expanding the capsule.
    internal readonly struct Capsule
    {
        private readonly V2 a;
        private readonly V2 b;
        private readonly V2 axis;
        private readonly double length;
        private readonly double radius;
        private readonly double minX, maxX, minDepth, maxDepth;

        public Capsule(V2 a, V2 b, double radius, Surface material, ContactKind kind, int bumper = -1)
        {
            this.a = a;
            this.b = b;
            this.radius = radius;
            Material = material;
            Kind = kind;
            Bumper = bumper;
            V2 segment = b - a;
            length = segment.Length;
            axis = length > 0 ? segment * (1 / length) : new V2();
            minX = Math.Min(a.X, b.X);
            maxX = Math.Max(a.X, b.X);
            minDepth = Math.Min(a.Depth, b.Depth);
            maxDepth = Math.Max(a.Depth, b.Depth);
        }

        public Surface Material { get; }
        public ContactKind Kind { get; }
        public int Bumper { get; }

        public V2 Nearest(V2 point)
        {
            return a + axis * PinballGame.Clamp(V2.Dot(point - a, axis), 0, length);
        }

        public bool Sweep(V2 start, V2 travel, double ballRadius, out SweepContact contact)
        {
            contact = default;
            double reach = ballRadius + radius;
            V2 end = start + travel;
            if (Math.Min(start.X, end.X) > maxX + reach || Math.Max(start.X, end.X) < minX - reach
                || Math.Min(start.Depth, end.Depth) > maxDepth + reach || Math.Max(start.Depth, end.Depth) < minDepth - reach)
                return false;

            V2 delta = start - Nearest(start);
            double gap = delta.Length;
            if (gap < reach - .000001)
            {
                V2 fallback = length > 0 ? axis.Perpendicular : new V2(1, 0);
                if (V2.Dot(fallback, travel) > 0)
                    fallback = fallback * -1;
                contact = new SweepContact(0, gap > .000001 ? delta * (1 / gap) : fallback, reach - gap);
                return true;
            }

            double travelSquared = travel.LengthSquared;
            if (travelSquared < .000000000001)
                return false;

            double earliest = double.PositiveInfinity;
            V2 normal = new V2();
            FindCap(a, start, travel, travelSquared, reach, ref earliest, ref normal);
            if (length > 0)
            {
                FindCap(b, start, travel, travelSquared, reach, ref earliest, ref normal);
                V2 side = axis.Perpendicular;
                double rate = V2.Dot(travel, side);
                if (Math.Abs(rate) > .00000001)
                {
                    double sign = rate < 0 ? 1 : -1;
                    double time = (sign * reach - V2.Dot(start - a, side)) / rate;
                    if (time >= -.00000001 && time <= 1 && time < earliest)
                    {
                        double along = V2.Dot(start + travel * time - a, axis);
                        if (along >= 0 && along <= length)
                        {
                            earliest = Math.Max(0, time);
                            normal = side * sign;
                        }
                    }
                }
            }

            if (double.IsPositiveInfinity(earliest))
                return false;
            contact = new SweepContact(earliest, normal, 0);
            return true;
        }

        private static void FindCap(V2 center, V2 start, V2 travel, double travelSquared, double radius,
                                    ref double earliest, ref V2 normal)
        {
            V2 delta = start - center;
            double projection = V2.Dot(delta, travel);
            if (projection >= 0)
                return;
            double discriminant = projection * projection - travelSquared * (delta.LengthSquared - radius * radius);
            if (discriminant < 0)
                return;
            double time = (-projection - Math.Sqrt(discriminant)) / travelSquared;
            if (time < -.00000001 || time > 1 || time >= earliest)
                return;
            earliest = Math.Max(0, time);
            normal = (delta + travel * earliest) * (1 / radius);
        }
    }
}



