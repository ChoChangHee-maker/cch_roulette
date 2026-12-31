using System;
using System.IO;
using System.Media;

namespace GiftPinball
{
    internal sealed class ImpactAudio : IDisposable
    {
        private const int Levels = 5;
        private readonly SoundPlayer[,] samples = new SoundPlayer[6, Levels];
        private TimeSpan nextSound = TimeSpan.Zero;

        public bool Enabled { get; set; } = true;

        public void Play(PinballImpact impact, TimeSpan now)
        {
            if (!Enabled || now < nextSound || impact.Impulse < 1.5)
                return;
            int kind = impact.Kind == ContactKind.Spring ? 0
                : (impact.Kind == ContactKind.Post || impact.Kind == ContactKind.Gate) ? 1
                                : (impact.Kind == ContactKind.Bumper || impact.Kind == ContactKind.Slingshot) ? 2
                : (impact.Kind == ContactKind.PortalIn || impact.Kind == ContactKind.PortalOut) ? 4
                : (impact.Kind == ContactKind.Booster || impact.Kind == ContactKind.Spinner || impact.Kind == ContactKind.Magnet || impact.Kind == ContactKind.Unstick) ? 5 : 3;
            int level = (int)PinballGame.Clamp(Math.Floor(impact.Impulse / 3.6), 0, Levels - 1);
            nextSound = now + TimeSpan.FromMilliseconds(39);
            var sample = samples[kind, level];

            try
            {
                if (sample == null)
                {
                    sample = MakeSample(kind, .044 + .041 * level);
                    samples[kind, level] = sample;
                }
                sample.Play();
            }
            catch (Exception error) when (error is InvalidOperationException || error is IOException || error is TimeoutException)
            {
                Enabled = false;
            }
        }

        private static SoundPlayer MakeSample(int kind, double volume)
        {
            const int rate = 22050;
            int samples = (int)(rate * (kind == 4 ? .22 : kind == 5 ? .125 : kind == 1 ? .102 : .074));
            var stream = new MemoryStream(44 + samples * 2);
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
            {
                writer.Write(new byte[] { 82, 73, 70, 70 });
                writer.Write(36 + samples * 2);
                writer.Write(new byte[] { 87, 65, 86, 69, 102, 109, 116, 32 });
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(rate);
                writer.Write(rate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(new byte[] { 100, 97, 116, 97 });
                writer.Write(samples * 2);
                var random = new Random(790 + kind);
                double frequency = kind == 1 ? 1440 : kind == 0 ? 230 : kind == 2 ? 370 : kind == 4 ? 510 : kind == 5 ? 420 : 118;
                double lastNoise = 0;
                for (int i = 0; i < samples; i++)
                {
                    double t = i / (double)rate;
                    double envelope = Math.Min(1, t * 1700) * Math.Exp(-t * (kind >= 4 ? 17 : kind == 1 ? 44 : 69));
                    double noise = random.NextDouble() * 2 - 1;
                    lastNoise += (noise - lastNoise) * (kind == 1 ? .63 : .19);
                    double click = (noise - lastNoise) * .36 * Math.Exp(-t * 185);
                    double sweep = kind == 4 ? t - 1.9 * t * t : kind == 5 ? t + 6 * t * t : t - t * t * 4;
                    double resonator = Math.Sin(2 * Math.PI * frequency * sweep) * envelope;
                    double body = .44 * resonator + .19 * Math.Sin(2 * Math.PI * frequency * 1.68 * t) * envelope;
                    writer.Write((short)(short.MaxValue * volume * (click + lastNoise * .39 * envelope + body)));
                }
            }

            stream.Position = 0;
            return new SoundPlayer(stream);
        }

        public void Dispose()
        {
            foreach (SoundPlayer sample in samples)
            {
                if (sample == null)
                    continue;
                Stream stream = sample.Stream;
                sample.Dispose();
                stream?.Dispose();
            }
        }
    }
}


