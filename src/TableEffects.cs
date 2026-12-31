using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace GiftPinball
{
    public sealed class TableEffects : FrameworkElement
    {
        private const int DustCount = 14;
        private readonly Spark[] sparks = new Spark[72];
        private readonly Dust[] dust = new Dust[DustCount];
        private readonly Random random = new Random(722);
        private readonly Pen[,] trails = new Pen[3, 6];
        private readonly Brush[,] hot = new Brush[3, 6];
        private readonly Brush[] halos = new Brush[3];
        private readonly Brush air = Soft(Color.FromArgb(30, 255, 152, 180), Color.FromArgb(0, 255, 152, 180));
        private readonly Brush rimHaze = Soft(Color.FromArgb(24, 254, 121, 182), Color.FromArgb(0, 254, 121, 182));
        private int nextSpark;
        private double ambientTime;
        private double invalidateAfter;
        private bool reduced;
        private Point ballHead, ballTail;
        private int trailAlpha;
        private bool trailVisible;
        private PinballScene pocketScene;
        private HashSet<int> closed = new HashSet<int>();
        private HashSet<int> allowed = new HashSet<int>();
        private readonly Dictionary<int, FormattedText> pocketLabels = new Dictionary<int, FormattedText>();
        private readonly Typeface pocketFont = new Typeface(new FontFamily("Gungsuh"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        private readonly SolidColorBrush pocketBackground = Ink("#EA211021");
        private readonly SolidColorBrush returnFill = Ink("#AF4E1648");
        private readonly SolidColorBrush openText = Ink("#FFF2A6");
        private readonly SolidColorBrush blockedText = Ink("#E5ABC5");
        private readonly Pen openPen = Outline("#E2BA60", 1.15);
        private readonly Pen blockedPen = Outline("#A45F83", 1.05);
        private readonly Pen returnRim = Outline("#F274C9", 1.7);
        private readonly Pen returnInner = Outline("#D051AD", .92);
        private bool trackingPockets;

        internal void SetPockets(PinballScene scene, IEnumerable<int> closedNumbers, IEnumerable<int> allowedNumbers)
        {
            pocketScene = scene;
            closed = new HashSet<int>(closedNumbers);
            allowed = new HashSet<int>(allowedNumbers);
            scene.SetPocketState(closed, allowed);
            InvalidateVisual();
        }

        private void DrawPockets(DrawingContext drawing)
        {
            if (pocketScene == null || pocketScene.Board.Numbers.Length <= 96)
                return;
            BoardLayout board = pocketScene.Board;
            for (int index = 0; index < board.Numbers.Length; index++)
            {
                V2 cup = board.Cup(index);
                if (!pocketScene.TryProject(cup, .24, out Point center) ||
                    center.X < -65 || center.X > ActualWidth + 65 || center.Y < -48 || center.Y > ActualHeight + 38)
                    continue;

                int number = board.Numbers[index];
                bool used = closed.Contains(number);
                bool blocked = !allowed.Contains(number);
                double scale = 16;
                if (pocketScene.TryProject(cup + new V2(.56, 0), .24, out Point edge))
                    scale = PinballGame.Clamp((edge - center).Length, 7, 38);
                if (board.Numbers.Length > 96)
                {
                    drawing.DrawEllipse(pocketBackground, blocked ? blockedPen : openPen, center, scale, scale * .54);
                    if (index > 0 && pocketScene.TryProject(new V2(board.BoundaryX(index), BoardLayout.LaneStart), .23, out Point railBack)
                        && pocketScene.TryProject(new V2(board.BoundaryX(index), .32), .23, out Point railFront))
                        drawing.DrawLine(blockedPen, railBack, railFront);
                }

                if (blocked && pocketScene.TryProject(board.ReturnMouth(index), .17, out Point mouth))
                {
                    double radius = scale * 1.36;
                    drawing.DrawEllipse(returnFill, returnRim, mouth, radius, radius * .55);
                    drawing.DrawEllipse(null, returnInner, mouth, radius * .70, radius * .37);
                    double phase = (ambientTime * 2.0 + index * .63) % (Math.PI * 2);
                    Point previous = mouth;
                    for (int sample = 1; sample <= 13; sample++)
                    {
                        double along = sample / 13.0;
                        double angle = phase + along * Math.PI * 2;
                        Point next = mouth + new Vector(Math.Cos(angle) * radius * .64 * along,
                                                       Math.Sin(angle) * radius * .32 * along);
                        drawing.DrawLine(returnInner, previous, next);
                        previous = next;
                    }
                }

                if (used)
                {
                    drawing.DrawEllipse(pocketBackground, blockedPen, center, scale, scale * .57);
                    drawing.DrawLine(blockedPen, center + new Vector(-scale * .38, -scale * .20),
                                     center + new Vector(scale * .38, scale * .20));
                    drawing.DrawLine(blockedPen, center + new Vector(-scale * .38, scale * .20),
                                     center + new Vector(scale * .38, -scale * .20));
                }
                else if (!blocked)
                {
                    drawing.DrawEllipse(null, openPen, center, scale, scale * .49);
                }

                FormattedText label = NumberLabel(number, blocked);
                double labelWidth = label.Width + 10;
                double py = Math.Min(ActualHeight - label.Height - 5, center.Y + scale * .34 + 1);
                var panel = new Rect(center.X - labelWidth * .5, py, labelWidth, label.Height + 1);
                drawing.DrawRoundedRectangle(pocketBackground, blocked ? blockedPen : openPen, panel, 5, 5);
                drawing.DrawText(label, new Point(center.X - label.Width * .5, py));
            }
        }

        private FormattedText NumberLabel(int number, bool blocked)
        {
            int key = blocked ? -number : number;
            if (!pocketLabels.TryGetValue(key, out FormattedText label))
            {
                label = new FormattedText(number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    pocketFont, 14, blocked ? blockedText : openText, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                pocketLabels.Add(key, label);
            }
            return label;
        }

        private static SolidColorBrush Ink(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static Pen Outline(string hex, double width)
        {
            var pen = new Pen(Ink(hex), width);
            pen.Freeze();
            return pen;
        }

        internal void ReduceDetail() => reduced = true;

        internal void TrackBall(PinballScene scene, PinballGame game)
        {
            trackingPockets = game.State == BallState.Rail || game.State == BallState.Playing || game.State == BallState.Warping || game.State == BallState.Draining;
            double weight = PinballGame.Clamp((game.Speed - 16) / 24, 0, 1);
            trailVisible = weight > .04 && (game.State == BallState.Rail || game.State == BallState.Playing)
                && scene.TryProject(game.Position - game.Direction * .20, game.BallHeight, out ballHead)
                && scene.TryProject(game.Position - game.Direction * (.24 + weight * .86), game.BallHeight, out ballTail);
            trailAlpha = (int)(weight * 4);
        }

        public TableEffects()
        {
            Color[] colors = {
                Color.FromRgb(255, 96, 176), Color.FromRgb(255, 221, 112), Color.FromRgb(253, 234, 203)
            };
            for (int hue = 0; hue < colors.Length; hue++)
            {
                Color color = colors[hue];
                halos[hue] = Soft(Alpha(color, 106), Alpha(color, 0));
                for (int alpha = 0; alpha < 6; alpha++)
                {
                    var trail = new SolidColorBrush(Alpha(color, (byte)(35 + alpha * 36)));
                    trail.Freeze();
                    var pen = new Pen(trail, hue == 2 ? 1 : 1.45);
                    pen.Freeze();
                    trails[hue, alpha] = pen;
                    var core = new SolidColorBrush(Alpha(Colors.White, (byte)(44 + alpha * 39)));
                    core.Freeze();
                    hot[hue, alpha] = core;
                }
            }

            for (int index = 0; index < DustCount; index++)
            {
                dust[index] = new Dust {
                    X = random.NextDouble(), Y = random.NextDouble(),
                    Radius = .52 + random.NextDouble() * 1.42,
                    Rate = .010 + random.NextDouble() * .019,
                    Phase = random.NextDouble() * 6.28
                };
            }
        }

        internal void Emit(PinballScene scene, PinballImpact impact)
        {
            if (impact.Impulse < 1.8)
                return;
            double weight = PinballGame.Clamp(impact.Impulse / 24, .11, 1);
            double height = impact.Kind == ContactKind.Landing ? .18 : .31;
            if (!scene.TryProject(impact.Position, height, out Point point) ||
                !scene.TryProject(impact.Position + impact.Normal * .9, height, out Point away))
                return;

            Vector screenNormal = away - point;
            if (screenNormal.LengthSquared < .01)
                screenNormal = new Vector(0, -1);
            screenNormal.Normalize();
            bool vortex = impact.Kind == ContactKind.PortalIn || impact.Kind == ContactKind.PortalOut || impact.Kind == ContactKind.ReturnPortal;
            int hue = impact.Kind == ContactKind.Bumper || impact.Kind == ContactKind.Spring || impact.Kind == ContactKind.PortalIn ? 0
                : impact.Kind == ContactKind.Post ? 2 : 1;
            int count = 3 + (int)(weight * (reduced ? 5 : 10)) + (vortex && !reduced ? 6 : 0);
            for (int index = 0; index < count; index++)
            {
                double spread = (random.NextDouble() - .5) * (vortex ? Math.PI * 2 : 2.1);
                var aim = new Vector(screenNormal.X * Math.Cos(spread) - screenNormal.Y * Math.Sin(spread),
                                     screenNormal.X * Math.Sin(spread) + screenNormal.Y * Math.Cos(spread));
                double speed = (42 + weight * 235) * (.42 + random.NextDouble() * .68);
                double lifetime = .13 + weight * .19 + random.NextDouble() * .16;
                sparks[nextSpark] = new Spark
                {
                    Position = point,
                    Velocity = aim * speed + new Vector(0, -39),
                    Life = lifetime,
                    MaxLife = lifetime,
                    Length = 2 + weight * 5 + random.NextDouble() * 3.5,
                    Hue = hue,
                    Glow = index == 0 ? 6 + weight * (vortex ? 59 : 24) : 0
                };
                nextSpark = (nextSpark + 1) % sparks.Length;
            }
            InvalidateVisual();
        }

        internal void Advance(double dt)
        {
            ambientTime += dt;
            bool active = trailVisible || trackingPockets;
            for (int index = 0; index < sparks.Length; index++)
            {
                ref Spark spark = ref sparks[index];
                if (spark.Life <= 0)
                    continue;
                spark.Life = Math.Max(0, spark.Life - dt);
                active = true;
                spark.Velocity += new Vector(0, 260 * dt);
                spark.Position += spark.Velocity * dt;
            }

            invalidateAfter -= dt;
            if (active || invalidateAfter <= 0)
            {
                InvalidateVisual();
                invalidateAfter = 1.0 / (reduced ? 10 : 15);
            }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            double width = ActualWidth, height = ActualHeight;
            drawingContext.DrawEllipse(air, null, new Point(width * .23, height * .14), width * .46, height * .39);
            drawingContext.DrawEllipse(rimHaze, null, new Point(width * .83, height * .22), width * .27, height * .37);

            for (int index = 0; index < (reduced ? DustCount / 2 : DustCount); index++)
            {
                Dust motes = dust[index];
                double x = width * (motes.X + .018 * Math.Sin(ambientTime * .26 + motes.Phase));
                double y = height * ((motes.Y + ambientTime * motes.Rate) % 1);
                int alpha = 1 + (int)(1.4 * (.5 + .5 * Math.Sin(ambientTime + motes.Phase)));
                drawingContext.DrawEllipse(hot[0, alpha], null, new Point(x, y), motes.Radius, motes.Radius);
            }

            if (trailVisible)
                drawingContext.DrawLine(trails[1, trailAlpha], ballTail, ballHead);
            DrawPockets(drawingContext);
            foreach (Spark spark in sparks)
            {
                if (spark.Life <= 0)
                    continue;

                double life = spark.Life / spark.MaxLife;
                int alpha = (int)Math.Min(5, life * 6);
                double speed = spark.Velocity.Length;
                if (spark.Glow > 0)
                {
                    double radius = spark.Glow * life;
                    drawingContext.DrawEllipse(halos[spark.Hue], null, spark.Position, radius, radius);
                }
                if (speed > 1)
                {
                    Point behind = spark.Position - spark.Velocity * (spark.Length * life / speed);
                    drawingContext.DrawLine(trails[spark.Hue, alpha], behind, spark.Position);
                }
                drawingContext.DrawEllipse(hot[spark.Hue, alpha], null, spark.Position, 1.25 * life, 1.25 * life);
            }
        }

        private static Brush Soft(Color center, Color outside)
        {
            var brush = new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(center, 0));
            brush.GradientStops.Add(new GradientStop(Alpha(center, (byte)(center.A * .35)), .46));
            brush.GradientStops.Add(new GradientStop(outside, 1));
            brush.Freeze();
            return brush;
        }

        private static Color Alpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

        private struct Spark
        {
            public Point Position;
            public Vector Velocity;
            public double Life, MaxLife, Length, Glow;
            public int Hue;
        }

        private struct Dust { public double X, Y, Radius, Rate, Phase; }
    }
}
