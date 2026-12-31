using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace GiftPinball
{
    internal enum Finish { Lacquer, Felt, Plastic, Rubber, Brass, BrushedSteel, Chrome }

    internal sealed class TableMaterials
    {
        private const int Size = 96;
        private readonly Dictionary<(Color, Finish), Material> surfaces = new Dictionary<(Color, Finish), Material>();

        public Material Get(Color color, Finish finish)
        {
            var key = (color, finish);
            if (!surfaces.TryGetValue(key, out Material material))
            {
                material = Create(color, finish);
                surfaces.Add(key, material);
            }
            return material;
        }

        private static Material Create(Color color, Finish finish)
        {
            var texture = BuildTexture(color, finish);
            var brush = new ImageBrush(texture) { Stretch = Stretch.Fill };
            brush.Freeze();
            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(brush));

            var profile = Profile.For(finish);
            double shine = (1 - profile.Roughness) * .65;
            Color tone = Blend(Color.FromRgb(255, 244, 224), color, profile.Metalness * .46);
            tone.A = (byte)Math.Round(255 * shine);
            double gloss = 4 + 112 * (1 - profile.Roughness) * (1 - profile.Roughness);
            material.Children.Add(new SpecularMaterial(new SolidColorBrush(tone), gloss));
            material.Freeze();
            return material;
        }

        private static BitmapSource BuildTexture(Color color, Finish finish)
        {
            Profile profile = Profile.For(finish);
            var height = new double[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    double xs = x / (double)(Size - 1), ys = y / (double)(Size - 1);
                    double coarse = Noise(xs * 12, ys * 11);
                    double fine = Hash(x, y);
                    double grain = Noise(xs * 8 + 1, ys * 58) * .54 + .46 * fine;
                    height[y * Size + x] = finish == Finish.Lacquer
                        ? .57 * Math.Sin(xs * 83 + coarse * 2.2 + ys * 5) + .37 * grain
                        : profile.Metalness > .3 ? grain + .12 * coarse : .43 * coarse + .57 * fine;
                }
            }

            var bytes = new byte[Size * Size * 4];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int index = y * Size + x;
                    double xs = x / (double)(Size - 1), ys = y / (double)(Size - 1);
                    double dx = height[y * Size + Math.Min(Size - 1, x + 1)] - height[y * Size + Math.Max(0, x - 1)];
                    double dy = height[Math.Min(Size - 1, y + 1) * Size + x] - height[Math.Max(0, y - 1) * Size + x];
                    double border = Math.Min(Math.Min(xs, 1 - xs), Math.Min(ys, 1 - ys));
                    double nick = Math.Max(0, Noise(xs * 43, ys * 42) - .47);
                    double wear = Math.Max(0, 1 - border * 17) * nick * profile.Wear;
                    double surface = 1 + (height[index] - .38) * profile.Texture
                        + (-dx * .53 + dy * .73) * profile.Relief;
                    double reflection = finish == Finish.Chrome
                        ? .28 * Math.Max(0, 1 - Math.Abs(ys - .29) * 8)
                            + .17 * Math.Max(0, 1 - Math.Abs(ys - .67) * 13) - .28 * ys
                        : 0;
                    double value = surface + reflection;
                    bytes[index * 4] = Channel(color.B, value, wear * .82);
                    bytes[index * 4 + 1] = Channel(color.G, value, wear * .94);
                    bytes[index * 4 + 2] = Channel(color.R, value, wear);
                    bytes[index * 4 + 3] = 255;
                }
            }

            var bitmap = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, null, bytes, Size * 4);
            bitmap.Freeze();
            return bitmap;
        }

        private static byte Channel(byte color, double modulation, double wear)
        {
            double value = (color / 255.0) * modulation;
            value += wear * (.92 - value);
            // A soft shoulder keeps worn edges and bright reflections from clipping.
            if (value > .84)
                value = .84 + (value - .84) / (1 + (value - .84) * 4.5);
            return (byte)Math.Round(PinballGame.Clamp(value, 0, 1) * 255);
        }

        private static Color Blend(Color a, Color b, double amount)
        {
            byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
            return Color.FromRgb(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
        }

        private static double Noise(double x, double y)
        {
            int i = (int)x, j = (int)y;
            double fx = x - i, fy = y - j;
            fx *= fx * (3 - 2 * fx);
            fy *= fy * (3 - 2 * fy);
            double a = Hash(i, j) * (1 - fx) + Hash(i + 1, j) * fx;
            double b = Hash(i, j + 1) * (1 - fx) + Hash(i + 1, j + 1) * fx;
            return a * (1 - fy) + b * fy;
        }

        private static double Hash(int x, int y)
        {
            unchecked
            {
                uint seed = (uint)(x * 73856093 ^ y * 19349663 ^ 8388593);
                seed ^= seed >> 13;
                seed *= 1274126177;
                return (seed & 0xffff) / 65535.0;
            }
        }

        private readonly struct Profile
        {
            public Profile(double roughness, double metalness, double relief, double texture, double wear)
            {
                Roughness = roughness;
                Metalness = metalness;
                Relief = relief;
                Texture = texture;
                Wear = wear;
            }

            public double Roughness { get; }
            public double Metalness { get; }
            public double Relief { get; }
            public double Texture { get; }
            public double Wear { get; }

            public static Profile For(Finish finish)
            {
                switch (finish)
                {
                    case Finish.Lacquer: return new Profile(.58, .02, .053, .088, .14);
                    case Finish.Felt: return new Profile(.94, 0, .11, .15, .12);
                    case Finish.Plastic: return new Profile(.37, .04, .035, .09, .34);
                    case Finish.Rubber: return new Profile(.86, 0, .082, .10, .09);
                    case Finish.Brass: return new Profile(.34, .82, .10, .11, .39);
                    case Finish.BrushedSteel: return new Profile(.47, .94, .105, .13, .36);
                    default: return new Profile(.16, .96, .025, .037, .03);
                }
            }
        }
    }
}

