using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Windows.Controls;

namespace GiftPinball
{
    internal sealed class PinballScene
    {
        private static readonly Color Cream = Color.FromRgb(255, 239, 217);
        private static readonly Color Gold = Color.FromRgb(255, 218, 98);
        private static readonly Color Coral = Color.FromRgb(255, 89, 160);
        private static readonly Color Mint = Color.FromRgb(255, 156, 197);

        private readonly Model3DGroup world = new Model3DGroup();
        private readonly Model3DGroup pocketStates = new Model3DGroup();
        private readonly Dictionary<int, Material> pocketNumberMaterials = new Dictionary<int, Material>();
        private readonly ModelVisual3D worldVisual = new ModelVisual3D();
        private GeneralTransform3DTo2D projection;
        private readonly TableMaterials finishes = new TableMaterials();
        private readonly Dictionary<Color, Material> paints = new Dictionary<Color, Material>();
        private readonly PerspectiveCamera camera;
        private readonly Point3D cameraTarget = new Point3D(-.12, -.18, -10.21);
        private readonly Vector3D cameraOffset = new Vector3D(7.4, 54.5, 61.5);
        private readonly TranslateTransform3D ball = new TranslateTransform3D();
        private readonly TranslateTransform3D ballShadow = new TranslateTransform3D();
        private readonly TranslateTransform3D plunger = new TranslateTransform3D();
        private readonly AxisAngleRotation3D gateRotation = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        private readonly AxisAngleRotation3D entranceRotation = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        private readonly AxisAngleRotation3D exitRotation = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        private readonly QuaternionRotation3D ballSpin = new QuaternionRotation3D();
        private readonly ModelVisual3D ballVisual = new ModelVisual3D();
        private readonly ModelVisual3D shadowVisual = new ModelVisual3D();
        private SolidColorBrush[] lamps;
        private double[] lampTime;
        private Color[] lampColors;
        private BoardLayout board;
        private Material artworkMaterial;
        private AxisAngleRotation3D[] spinnerRotations;
        private double trackedX;
        private bool ballVisible = true;
        private double baseFov, speedFov, shake, shakeTime, springRecoil;

        public PinballScene(Viewport3D view, BoardLayout layout)
        {
            View = view;
            camera = new PerspectiveCamera(cameraTarget + cameraOffset, -cameraOffset, new Vector3D(0, 1, 0), 12)
            {
                NearPlaneDistance = 20,
                FarPlaneDistance = 112
            };
            view.Camera = camera;
            view.SizeChanged += (sender, args) => FitCamera();
            worldVisual.Content = world;
            view.Children.Add(worldVisual);

            Rebuild(layout);

            shadowVisual.Content = Prism(Ellipse(new V2(.10, .095), .33, .26), .156, .160, Shadow(146));
            shadowVisual.Transform = ballShadow;
            view.Children.Add(shadowVisual);
            ballVisual.Content = Sphere(FinishFor("#E0DDE3", Finish.Chrome), PinballGame.BallRadius);
            var motion = new Transform3DGroup();
            motion.Children.Add(new RotateTransform3D(ballSpin));
            motion.Children.Add(ball);
            ballVisual.Transform = motion;
            view.Children.Add(ballVisual);
            FitCamera();
        }

        private Viewport3D View { get; }
        public BoardLayout Board => board;

        public void Rebuild(BoardLayout layout)
        {
            board = layout;
            world.Children.Clear();
            pocketStates.Children.Clear();
            world.Children.Add(new AmbientLight(Color.FromRgb(138, 107, 121)));
            world.Children.Add(new DirectionalLight(Color.FromRgb(255, 238, 212), new Vector3D(-.65, -1, .57)));
            world.Children.Add(new DirectionalLight(Color.FromRgb(131, 72, 111), new Vector3D(.72, -.61, .54)));
            world.Children.Add(new DirectionalLight(Color.FromRgb(183, 90, 131), new Vector3D(.23, -.53, -.97)));

            lamps = new SolidColorBrush[board.Bumpers.Length];
            lampTime = new double[lamps.Length];
            lampColors = new Color[lamps.Length];
            spinnerRotations = board.Rotors.Select(point => new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0)).ToArray();
            trackedX = board.Separator - board.Left > 38 ? board.LaunchX - 8 : 0;
            BuildCabinet();
            BuildPlayfield();
            BuildFixtures();
            AddCabinetDetails();
            BuildPocketRow();
            BatchStaticFixtures();
            world.Children.Add(pocketStates);
            FitCamera();
        }

        public void SetPocketState(ISet<int> closed, ISet<int> allowed)
        {
            pocketStates.Children.Clear();
            if (board.Numbers.Length > 96)
                return;

            Material hatch = FinishFor("#54233B", Finish.BrushedSteel);
            Material cross = Glow(Hex("#E885A9"), .33);
            Material portalRim = Glow(Hex("#F06BBE"), .41);
            Material portalCore = Paint("#592046");
            for (int index = 0; index < board.Numbers.Length; index++)
            {
                int number = board.Numbers[index];
                bool used = closed.Contains(number);
                bool active = allowed.Contains(number);
                V2 cup = board.Cup(index);
                if (used)
                {
                    pocketStates.Children.Add(Cylinder(cup, BoardLayout.CupRadius * .94, .183, .242, hatch));
                    pocketStates.Children.Add(Segment(cup + new V2(-.23, -.20), cup + new V2(.23, .20), .061, .242, .254, cross));
                    pocketStates.Children.Add(Segment(cup + new V2(-.23, .20), cup + new V2(.23, -.20), .061, .242, .254, cross));
                }

                if (!active)
                {
                    V2 mouth = board.ReturnMouth(index);
                    pocketStates.Children.Add(Cylinder(mouth, .67, .158, .177, portalCore));
                    pocketStates.Children.Add(Ribbon(Ellipse(mouth, .73, .68, 40, true), .069, .177, .199, portalRim));
                    V2[] swirl = Enumerable.Range(0, 25).Select(step =>
                    {
                        double t = step / 24.0;
                        double angle = t * Math.PI * 2.35 + .5;
                        return mouth + new V2(Math.Cos(angle) * (.12 + t * .45), Math.Sin(angle) * (.09 + t * .42));
                    }).ToArray();
                    pocketStates.Children.Add(Ribbon(swirl, .042, .18, .209, portalRim));
                }

                double halfWidth = Math.Min(.48, board.LanePitch * .34);
                pocketStates.Children.Add(NumberPlate(cup.X, halfWidth, NumberLabelMaterial(number, active)));
            }
        }

        private static GeometryModel3D NumberPlate(double x, double halfWidth, Material material)
        {
            const double front = .135, low = .122, high = .613;
            var mesh = new MeshGeometry3D
            {
                Positions = new Point3DCollection
                {
                    new Point3D(x - halfWidth, low, front), new Point3D(x + halfWidth, low, front),
                    new Point3D(x + halfWidth, high, front), new Point3D(x - halfWidth, high, front)
                },
                TextureCoordinates = new PointCollection { new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0) },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 }
            };
            return Model(mesh, material);
        }
        private Material NumberLabelMaterial(int number, bool active)
        {
            int key = active ? number : -number;
            if (pocketNumberMaterials.TryGetValue(key, out Material material))
                return material;

            var title = new FormattedText(number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Gungsuh"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                37, new SolidColorBrush(active ? Hex("#FFF0AA") : Hex("#ECB7D3")), 1);
            var badge = new DrawingGroup();
            using (DrawingContext draw = badge.Open())
            {
                draw.DrawRectangle(new SolidColorBrush(active ? Hex("#391626") : Hex("#492741")), null, new Rect(0, 0, 84, 54));
                draw.DrawRoundedRectangle(null,
                    new Pen(new SolidColorBrush(active ? Hex("#EABF64") : Hex("#AE6788")), 2.75),
                    new Rect(2, 2, 80, 50), 8, 8);
                draw.DrawText(title, new Point((84 - title.Width) * .5, (54 - title.Height) * .5 - .4));
            }
            var ink = new DrawingBrush(badge) { Stretch = Stretch.Fill };
            material = new EmissiveMaterial(ink);
            material.Freeze();
            pocketNumberMaterials.Add(key, material);
            return material;
        }

        private void BuildPocketRow()
        {
            if (board.Numbers.Length > 96)
                return;

            Material divider = FinishFor("#AF4A6C", Finish.BrushedSteel);
            Material cap = Glow(Gold, .25);
            Material cup = Paint("#230921");
            Material rim = FinishFor("#DB9A4B", Finish.Brass);
            for (int index = 0; index < board.Numbers.Length; index++)
            {
                V2 center = board.Cup(index);
                Add(Cylinder(center, BoardLayout.CupRadius * .91, .149, .183, cup));
                Add(Ribbon(Ellipse(center, BoardLayout.CupRadius, .47, 27, true), .09, .175, .234, rim));
                if (index == 0)
                    continue;

                double x = board.BoundaryX(index);
                V2 from = new V2(x, .29), to = new V2(x, BoardLayout.LaneStart);
                Add(Segment(from, to, .14, .149, .39, divider));
                Add(Segment(from, to, .084, .378, .412, cap));
                Add(Cylinder(to, .10, .151, .425, cap));
            }
        }

        public void Pulse(int index) => lampTime[index] = .29;

        public void React(PinballImpact impact)
        {
            if (impact.Bumper >= 0)
                Pulse(impact.Bumper);
            double intensity = PinballGame.Clamp((impact.Impulse - 1.1) / 24, 0, 1);
            shake = Math.Min(1.15, Math.Max(shake, intensity) + intensity * .07);
            if (impact.Kind == ContactKind.Spring)
                springRecoil = .24 + intensity * .22;
        }

        public void Update(PinballGame game, double power, bool showBall, double dt, double interpolation = 1)
        {
            V2 position = game.PreviousPosition + (game.Position - game.PreviousPosition) * interpolation;
            ball.OffsetX = ballShadow.OffsetX = position.X;
            ball.OffsetZ = ballShadow.OffsetZ = -position.Depth;
            ball.OffsetY = game.PreviousHeight + (game.BallHeight - game.PreviousHeight) * interpolation;
            ballShadow.OffsetY = ball.OffsetY < .23 ? -.19 : 0;

            V2 direction = game.Direction;
            if (showBall && dt > 0 && game.Spin > .05 && direction.LengthSquared > .1)
            {
                Vector3D axis = new Vector3D(-direction.Depth, 0, -direction.X);
                Quaternion orientation = new Quaternion(axis, Math.Min(160, game.Spin * dt * 180 / Math.PI)) * ballSpin.Quaternion;
                orientation.Normalize();
                ballSpin.Quaternion = orientation;
            }
            else if (game.State == BallState.Ready)
                ballSpin.Quaternion = Quaternion.Identity;

            springRecoil *= Math.Exp(-dt * 15);
            plunger.OffsetZ = Math.Max(power, game.PullOnRelease) * 1.32 + Math.Sin(shakeTime * 66) * springRecoil * .22;
            gateRotation.Angle = -62 * game.GateOpening;
            for (int index = 0; index < spinnerRotations.Length; index++)
                spinnerRotations[index].Angle = game.RotorAngles[index] * 180 / Math.PI;
            if (game.State == BallState.Playing || game.State == BallState.Warping)
            {
                entranceRotation.Angle = shakeTime * 128 % 360;
                exitRotation.Angle = -shakeTime * 98 % 360;
            }
            if (ballVisible != showBall)
            {
                ballVisible = showBall;
                if (showBall)
                {
                    View.Children.Add(shadowVisual);
                    View.Children.Add(ballVisual);
                }
                else
                {
                    View.Children.Remove(ballVisual);
                    View.Children.Remove(shadowVisual);
                }
            }

            for (int index = 0; index < lamps.Length; index++)
            {
                if (lampTime[index] <= 0)
                    continue;

                lampTime[index] = Math.Max(0, lampTime[index] - dt);
                lamps[index].Color = Mix(lampColors[index], Colors.White, lampTime[index] / .29);
            }

            UpdateCamera(showBall ? game.Speed : 0, game.Position.X, dt);
        }

        public bool TryProject(V2 position, double height, out Point screen)
        {
            screen = new Point();
            if (View.ActualWidth <= 0 || View.ActualHeight <= 0)
                return false;
            if (projection == null)
                projection = worldVisual.TransformToAncestor(View);
            return projection != null && projection.TryTransform(Point(position, height), out screen)
                && !double.IsNaN(screen.X) && !double.IsNaN(screen.Y);
        }
        private void FitCamera()
        {
            projection = null;
            if (View.ActualHeight <= 0 || View.ActualWidth <= 0)
                return;

            double aspect = View.ActualWidth / View.ActualHeight;
            double halfAngle;
            if (board.Separator - board.Left > 38)
            {
                double width = Math.Max(41, 17.25 * aspect);
                halfAngle = Math.Atan(width / (2 * cameraOffset.Length));
            }
            else
            {
                Vector3D forward = -cameraOffset;
                forward.Normalize();
                Vector3D right = Vector3D.CrossProduct(forward, new Vector3D(0, 1, 0));
                right.Normalize();
                Vector3D up = Vector3D.CrossProduct(right, forward);
                Point3D eye = cameraTarget + cameraOffset;
                double horizontal = 0, vertical = 0;
                foreach (double x in new[] { board.Left - .70, board.Right + .68 })
                {
                    foreach (double z in new[] { .99, -PinballGame.FieldTop - .66 })
                    {
                        foreach (double y in new[] { -1.18, .79 })
                        {
                            Vector3D toCorner = new Point3D(x, y, z) - eye;
                            double distance = Vector3D.DotProduct(toCorner, forward);
                            horizontal = Math.Max(horizontal, Math.Abs(Vector3D.DotProduct(toCorner, right) / distance));
                            vertical = Math.Max(vertical, Math.Abs(Vector3D.DotProduct(toCorner, up) / distance));
                        }
                    }
                }
                halfAngle = Math.Atan(Math.Max(horizontal, vertical * aspect) * 1.045);
            }
            baseFov = halfAngle * 360 / Math.PI;
            camera.FieldOfView = baseFov + speedFov;
        }

        private void UpdateCamera(double speed, double ballX, double dt)
        {
            shakeTime += dt;
            shake *= Math.Exp(-dt * 11.5);
            if (shake < .0015)
                shake = 0;
            double widened = PinballGame.Clamp((speed - 7.5) / 23, 0, 1) * .74;
            speedFov += (widened - speedFov) * (1 - Math.Exp(-dt * 7.4));
            if (speedFov < .001 && widened == 0)
                speedFov = 0;
            double horizontal = Math.Sin(shakeTime * 88) * shake * .049;
            double vertical = Math.Cos(shakeTime * 112) * shake * .038;
            var jitter = new Vector3D(horizontal, vertical, 0);
            double desiredX = board.Separator - board.Left > 38 ? ClampCameraX(ballX) : 0;
            trackedX += (desiredX - trackedX) * (1 - Math.Exp(-dt * 9.5));
            camera.Position = cameraTarget + new Vector3D(trackedX, 0, 0) + cameraOffset + jitter;
            camera.LookDirection = -cameraOffset + jitter * .65;
            camera.UpDirection = new Vector3D(horizontal * .059, 1, 0);
            if (baseFov > 0)
                camera.FieldOfView = baseFov + speedFov;
            projection = null;
        }

        private double ClampCameraX(double x) => PinballGame.Clamp(x, board.Left + 14, board.Right - 14);

        private void BuildCabinet()
        {
            double sideWidth = board.Side;
            Material navy = FinishFor("#391321", Finish.Plastic);
            Material lower = FinishFor("#2A0F1B", Finish.Rubber);
            Material side = FinishFor("#983961", Finish.Plastic);
            Material seam = FinishFor("#AE7A43", Finish.Brass);
            Material trim = Paint("#642944");
            Material pool = Paint("#3C1027");

            Add(Prism(Ellipse(new V2(.5, 6.12 + PinballGame.BackExtension * .5), 5.91 + sideWidth, 8.43 + PinballGame.BackExtension * .5), -1.25, -1.24, Shadow(166)));
            Add(Prism(Ellipse(new V2(.52, 6.01 + PinballGame.BackExtension * .5), 5.37 + sideWidth, 7.88 + PinballGame.BackExtension * .5), -1.23, -1.22, Shadow(136)));
            Add(Prism(Rounded(-4.63 - sideWidth, 4.70 + sideWidth, -.83, 13.30 + PinballGame.BackExtension, .90), -1.15, -.77, lower));
            Add(Prism(Rounded(-4.79 - sideWidth, 4.78 + sideWidth, -.93, 13.38 + PinballGame.BackExtension, 1.02), -.89, -.42, navy));
            Add(Prism(Rounded(-4.72 - sideWidth, 4.68 + sideWidth, -.82, 13.31 + PinballGame.BackExtension, 1.00), -.45, .015, side));
            Add(Prism(Rounded(-4.63 - sideWidth, 4.60 + sideWidth, -.77, 13.22 + PinballGame.BackExtension, .94), -.019, .094, seam));
            Add(Prism(Rounded(-4.53 - sideWidth, 4.52 + sideWidth, -.67, 13.12 + PinballGame.BackExtension, .85), .084, .127, trim));
            Add(Prism(Rounded(-4.28 - sideWidth, 4.25 + sideWidth, -.39, 12.97 + PinballGame.BackExtension, .68), .119, .137, pool));

            V2[] rim = Rounded(-4.38 - sideWidth, 4.46 + sideWidth, -.48, 13.01 + PinballGame.BackExtension, .76);
            var wall = new List<V2> { new V2(4.38 + sideWidth, .23) };
            wall.AddRange(rim.TakeWhile(point => point.Depth > .22));
            Add(Ribbon(wall, .215, .127, .69, side));
            Add(Ribbon(wall, .250, .651, .731, trim));
            Add(Ribbon(wall, .144, .718, .761, Paint("#FF4B9E")));

            Add(Segment(new V2(board.Left + .52, -.56), new V2(board.Separator - .22, -.56), .15, .134, .43, trim));
            Add(Segment(new V2(board.Left + .53, -.57), new V2(board.Separator - .23, -.57), .066, .422, .446, Glow(Gold, .14)));

            // Cabinet-mounted indicator lights.
            for (int index = 0; index < 5; index++)
            {
                double x = -3.37 - sideWidth + .36 * index;
                Add(Cylinder(new V2(x, -.34), .106, .148, .164, lower));
                Add(Cylinder(new V2(x, -.34), .072, .161, .205, Glow(index < 3 ? Gold : Mint, .24)));
            }

            Add(Prism(Rounded(3.24 + sideWidth, 4.10 + sideWidth, -.69, .58, .20), .12, .37, navy));
            Add(Prism(Rounded(3.31 + sideWidth, 4.04 + sideWidth, -.63, .51, .17), .35, .42, Paint("#A36265")));
            Add(Prism(Rounded(3.43 + sideWidth, 3.92 + sideWidth, -.62, .24, .14), .412, .44, lower));
        }

        private void BuildPlayfield()
        {
            const double back = PinballGame.BackExtension;
            double sideWidth = board.Side;
            double top = 12.77 + back;
            if (artworkMaterial == null)
            {
                var artwork = new BitmapImage();
                var resource = Application.GetResourceStream(new Uri("/GiftPinball;component/PlayfieldArtwork.png", UriKind.Relative));
                using (var stream = resource.Stream)
                {
                    artwork.BeginInit();
                    artwork.CacheOption = BitmapCacheOption.OnLoad;
                    artwork.DecodePixelWidth = 1024;
                    artwork.StreamSource = stream;
                    artwork.EndInit();
                }
                artwork.Freeze();
    
                var coating = new MaterialGroup();
                coating.Children.Add(new DiffuseMaterial(new ImageBrush(artwork) { Stretch = Stretch.Fill }));
                coating.Children.Add(new EmissiveMaterial(new ImageBrush(artwork) { Stretch = Stretch.Fill, Opacity = .15 }));
                coating.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(40, 255, 217, 224)), 36));
                coating.Freeze();
                artworkMaterial = coating;
            }
            double left = -4.15 - sideWidth, right = 3.10 + sideWidth;
            double center = (left + right) * .5;
            double artWidth = Math.Min(right - left, (top - .37) * .72);
            double artLeft = center - artWidth * .5, artRight = center + artWidth * .5;
            Add(Prism(Rounded(left, right, .37, top, .37), .133, .143, FinishFor("#652645", Finish.Lacquer)));
            Add(Prism(Rounded(artLeft, artRight, .37, top, .27), .142, .148, artworkMaterial));
            AddWingArtwork(left, artLeft, top, false);
            AddWingArtwork(artRight, right, top, true);
            Material pinstripe = Paint("#B33072");
            Add(Ribbon(new[] { new V2(-3.98 - sideWidth, 1.75), new V2(-3.98 - sideWidth, top - .28),
                               new V2(2.81 + sideWidth, top - .28), new V2(2.81 + sideWidth, 1.75) }, .028, .147, .151, pinstripe));

            var launchLine = Enumerable.Range(0, 58).Select(index =>
            {
                double depth = .56 + (PinballGame.BendEnd - .56) * index / 57;
                return new V2(board.LaunchPath(depth), depth);
            }).ToArray();
            Add(Ribbon(launchLine, .84, .143, .151, FinishFor("#70334D", Finish.BrushedSteel)));
            Material marker = Glow(Gold, .13);
            for (double depth = 1.58; depth < PinballGame.BendStart - .39; depth += .66)
                Add(Segment(new V2(board.LaunchX, depth), new V2(board.LaunchX, depth + .23), .042, .153, .159, marker));

            V2[] outerTurn =
            {
                new V2(4.18 + sideWidth, 10.11 + back), new V2(4.18 + sideWidth, 11.82 + back),
                new V2(3.88 + sideWidth, 12.39 + back), new V2(3.28 + sideWidth, 12.70 + back)
            };
            Add(Ribbon(outerTurn, .162, .14, .43, Paint("#552138")));
            Add(Ribbon(outerTurn, .13, .421, .471, Glow(Gold, .13)));
        }

        private void AddWingArtwork(double left, double right, double top, bool rightWing)
        {
            double wall = rightWing ? right - .1 : left + .1;
            double inner = rightWing ? left : right;
            double sign = Math.Sign(inner - wall);
            double span = Math.Abs(inner - wall);
            if (span < .35)
                return;

            Material tracks = Paint(rightWing ? "#9B3864" : "#A63267");
            Material fine = Paint("#E14F8D");
            Material amber = Paint("#A86D48");
            double guide = wall + sign * Math.Min(.56, span * .17);
            Add(Segment(new V2(guide, 1.50), new V2(guide, top - .55), .047, .148, .153, tracks));
            for (double depth = 3.10; depth < top - .54; depth += 3.16)
            {
                double reach = Math.Min(1.39, span * .31);
                Add(Ribbon(new[] { new V2(guide, depth), new V2(guide + sign * reach * .40, depth + .56),
                                   new V2(guide + sign * reach, depth + .56) },
                           .051, .149, .155, fine));
                Add(Segment(new V2(guide + sign * .13, depth + .79),
                            new V2(guide + sign * Math.Min(.56, span * .22), depth + 1.10), .045, .15, .155, amber));
            }
        }

        private void AddMagnet(int index)
        {
            V2 center = board.Magnets[index];
            var baseMat = FinishFor("#A1476B", Finish.Plastic);
            var poleA = Glow(Hex("#FF66A8"), .47);
            var poleB = Glow(Gold, .45);
            Add(Cylinder(center, .62, .150, .223, baseMat));
            Add(Cylinder(center, .50, .208, .227, Paint("#54233C")));
            for (int arm = 0; arm < 2; arm++)
            {
                double arcStart = arm == 0 ? .36 : Math.PI + .36;
                V2[] arc = Enumerable.Range(0, 17).Select(step =>
                {
                    double a = arcStart + (Math.PI - .72) * step / 16;
                    return center + new V2(Math.Cos(a), Math.Sin(a)) * .48;
                }).ToArray();
                Add(Ribbon(arc, .079, .22, .277, arm == 0 ? poleA : poleB));
            }
            double sign = board.MagnetPolarity[index];
            var point = center + new V2(.26 * sign, 0);
            Add(Ribbon(new[] { center + new V2(-.17 * sign, -.18), point, center + new V2(-.17 * sign, .18) },
                       .055, .229, .251, poleB));
        }

        private void BuildFixtures()
        {
            Material redSides = FinishFor("#9B275B", Finish.Plastic);
            Material coralTop = finishes.Get(Coral, Finish.Plastic);
            Material amberTop = finishes.Get(Gold, Finish.Brass);
            Material dark = Paint("#512038");

            V2[] separator =
            {
                new V2(board.Separator, .53), new V2(board.Separator, 10.29 + PinballGame.BackExtension),
                new V2(2.82 + board.Side, 10.79 + PinballGame.BackExtension), board.GateHinge
            };
            Add(Ribbon(separator, .27, .14, .245, dark));
            Add(Ribbon(separator, .20, .235, .59, redSides));
            Add(Ribbon(separator, .177, .575, .625, coralTop));
            Add(Cylinder(separator[0], .10, .24, .61, coralTop));




            for (int index = 0; index < board.Bumpers.Length; index++)
                AddBumper(index);

            for (int index = 0; index < board.Rails.Length; index++)
            {
                Material side = FinishFor(index % 2 == 0 ? "#8E305E" : "#A76137", Finish.Plastic);
                Material cap = FinishFor(index % 2 == 0 ? "#FF75B0" : "#FFD773", Finish.BrushedSteel);
                AddGuide(board.Rails[index], side, cap);
            }
            AddWormhole(board.SidePortal, Coral, entranceRotation);
            AddWormhole(board.SidePortalExit, Gold, exitRotation);
            for (int index = 0; index < board.BoostPads.Length; index++)
                AddBooster(index);
            for (int index = 0; index < board.Magnets.Length; index++)
                AddMagnet(index);
            foreach (V2[] sling in board.Slingshots)
                AddSlingshot(sling);
            for (int index = 0; index < board.Rotors.Length; index++)
                AddSpinner(index);
            AddGate();
            AddPlunger();
        }
        private void AddWormhole(V2 center, Color color, AxisAngleRotation3D rotation)
        {
            double radius = BoardLayout.PortalRadius;
            Add(Prism(Ellipse(center, radius * 1.46, radius * 1.46), .149, .155, Shadow(169)));
            Add(Cylinder(center, radius * .75, .155, .171, Paint("#200A25")));
            Add(Ribbon(Ellipse(center, radius * 1.09, radius * 1.09, 42, true), .15, .156, .26, FinishFor("#7D2455", Finish.BrushedSteel)));
            Add(Ribbon(Ellipse(center, radius * 1.09, radius * 1.09, 42, true), .065, .256, .273, Glow(color, .54)));
            Add(Ribbon(Ellipse(center, radius * .73, radius * .73, 37, true), .039, .17, .186, Glow(Mix(color, Cream, .38), .30)));

            var vortex = new Model3DGroup();
            for (int arm = 0; arm < 3; arm++)
            {
                V2[] curve = Enumerable.Range(0, 18).Select(index =>
                {
                    double fraction = index / 17.0;
                    double angle = arm * 2 * Math.PI / 3 + fraction * 1.72;
                    double arcRadius = radius * (.16 + fraction * .62);
                    return center + new V2(Math.Cos(angle), Math.Sin(angle)) * arcRadius;
                }).ToArray();
                vortex.Children.Add(Ribbon(curve, .040, .178, .184, Glow(color, .55)));
            }
            vortex.Transform = new RotateTransform3D(rotation, Point(center, 0));
            Add(vortex);
        }

        private void AddBooster(int index)
        {
            V2 center = board.BoostPads[index];
            V2 forward = board.BoostAims[index];
            V2 across = forward.Perpendicular;
            Material rim = Glow(Hex("#FFAC45"), .34);
            Material arrow = Glow(Gold, .58);
            Add(Cylinder(center, .61, .150, .158, Paint("#6B2640")));
            Add(Ribbon(Ellipse(center, .56, .56, 34, true), .054, .157, .173, rim));
            for (int marker = -1; marker <= 1; marker++)
            {
                V2 middle = center + forward * (marker * .205);
                Add(Ribbon(new[] { middle - across * .247, middle + forward * .157, middle + across * .247 },
                           .061, .162, .180, arrow));
            }
        }

        private void AddSpinner(int index)
        {
            V2 center = board.Rotors[index];
            Material spine = FinishFor("#9F2F61", Finish.Plastic);
            Material goldTrim = Glow(Gold, .29);
            Material pinkTrim = Glow(Coral, .34);
            Add(Ribbon(Ellipse(center, .99, .99, 42, true), .035, .147, .151, Paint("#AE4980")));
            Add(Cylinder(center, .35, .147, .23, FinishFor("#642343", Finish.Rubber)));
            var rotor = new Model3DGroup();
            var arm = new V2(BoardLayout.RotorRadius, 0);
            rotor.Children.Add(Segment(center - arm, center + arm, .208, .232, .496, spine));
            rotor.Children.Add(Segment(center, center + arm, .139, .477, .545, goldTrim));
            rotor.Children.Add(Segment(center - arm, center, .139, .477, .545, pinkTrim));
            rotor.Children.Add(Cylinder(center - arm, .107, .19, .545, pinkTrim));
            rotor.Children.Add(Cylinder(center + arm, .107, .19, .545, goldTrim));
            rotor.Children.Add(Cylinder(center, .184, .25, .609, goldTrim));
            rotor.Transform = new RotateTransform3D(spinnerRotations[index], Point(center, 0));
            Add(rotor);
        }

        private void AddSlingshot(V2[] path)
        {
            Material bottom = FinishFor("#9C2F62", Finish.Rubber);
            Material top = FinishFor("#FFD261", Finish.Brass);
            Add(Prism(path, .151, .365, bottom));
            Add(Prism(path, .354, .461, top));
            Add(Ribbon(new[] { path[0], path[1], path[2], path[0] }, .078, .411, .474, Glow(Coral, .40)));
        }

        private void AddGuide(V2[] path, Material sides, Material top)
        {
            Add(Ribbon(path, .62, .151, .155, Shadow(159)));
            Add(Ribbon(path, .316, .15, .215, Paint("#5E253D")));
            Add(Ribbon(path, .229, .20, .48, sides));
            Add(Ribbon(path, .190, .47, .535, top));
            foreach (V2 end in path)
                Add(Cylinder(end, .088, .223, .534, top));
        }

        private void AddBumper(int index)
        {
            Bumper bumper = board.Bumpers[index];
            V2 center = bumper.Center;
            double radius = bumper.Radius;
            bool post = bumper.IsPost;
            Color color = post ? Mint : new[] { Coral, Gold, Mint, Gold, Coral }[index % 5];
            Material skirt = FinishFor(post ? "#6D2E4A" : "#50243D", Finish.Rubber);
            Material top = finishes.Get(color, post ? Finish.BrushedSteel : Finish.Plastic);

            Add(Prism(Ellipse(center + new V2(.08, .105), radius + .12, radius + .16),
                      .155, .161, Shadow(153)));
            Add(Cylinder(center, radius + .047, .152, .201, skirt));
            Add(Cylinder(center, radius * .78, .20, post ? .42 : .54, Pearlescent(Mix(color, Hex("#5F2342"), .34), Cream, 24)));
            Add(Cylinder(center, radius, post ? .34 : .452, post ? .459 : .55, top));

            Color lampColor = Mix(color, Hex("#561937"), .22);
            lampColors[index] = lampColor;
            lamps[index] = new SolidColorBrush(lampColor);
            var lampGroup = new MaterialGroup();
            lampGroup.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            lampGroup.Children.Add(new EmissiveMaterial(lamps[index]));
            double cap = post ? .48 : .588;
            Add(Cylinder(center, radius * .85, cap - .036, cap, lampGroup));
            Add(Cylinder(center, radius * .55, cap - .005, cap + .022, top));
            if (!post)
            {
                double mark = .144;
                Add(Segment(center + new V2(-mark, 0), center + new V2(mark, 0), .056, cap + .021, cap + .025, Paint("#FFF1CE")));
                Add(Segment(center + new V2(0, -mark), center + new V2(0, mark), .056, cap + .021, cap + .025, Paint("#FFF1CE")));
            }
        }

        private void AddGate()
        {
            V2 hinge = board.GateHinge;
            V2 tip = board.GateTip;
            var mechanism = new Model3DGroup();
            Material frame = FinishFor("#A44B70", Finish.BrushedSteel);
            Material cap = FinishFor("#FFE69D", Finish.BrushedSteel);
            mechanism.Children.Add(Segment(hinge, tip, .166, .30, .59, frame));
            mechanism.Children.Add(Segment(hinge, tip, .112, .572, .621, cap));
            mechanism.Children.Add(Cylinder(tip, .073, .31, .605, cap));
            mechanism.Transform = new RotateTransform3D(gateRotation, Point(hinge, 0));
            Add(mechanism);
            Add(Cylinder(hinge, .141, .14, .663, frame));
            Add(Cylinder(hinge, .101, .64, .688, cap));
        }
        private void AddPlunger()
        {
            var handle = new Model3DGroup { Transform = plunger };
            Material silver = FinishFor("#E6C2B7", Finish.BrushedSteel);
            Material jade = FinishFor("#FF75A4", Finish.Rubber);
            Material brass = finishes.Get(Gold, Finish.Brass);
            V2 from = new V2(board.LaunchX, .68);
            V2 to = new V2(board.LaunchX, -.88);
            handle.Children.Add(Rod(from, to, .052, .34, silver));
            handle.Children.Add(Rod(new V2(from.X, -.68), new V2(from.X, -1.06), .138, .34, jade));
            handle.Children.Add(Rod(new V2(from.X, -1.04), new V2(from.X, -1.21), .192, .34, brass));
            handle.Children.Add(Rod(new V2(from.X, -1.21), new V2(from.X, -1.39), .167, .34, brass));
            Add(handle);
        }

        private void AddCabinetDetails()
        {
            var frameMetal = FinishFor("#E3A36F", Finish.BrushedSteel);
            var slot = Paint("#562B43");
            var hardware = new[]
            {
                new V2(-4.28 - board.Side, .79), new V2(4.29 + board.Side, 2.22),
                new V2(-4.26 - board.Side, 6.44), new V2(4.34 + board.Side, 7.55),
                new V2(-3.76 - board.Side, 12.42 + PinballGame.BackExtension), new V2(3.89 + board.Side, 12.31 + PinballGame.BackExtension)
            };
            foreach (V2 item in hardware)
            {
                Add(Cylinder(item, .076, .702, .777, frameMetal));
                Add(Segment(item + new V2(-.043, -.028), item + new V2(.043, .028), .018, .776, .779, slot));
            }

            Material bracket = FinishFor("#CC9751", Finish.Brass);
            Add(Ribbon(new[] { new V2(-3.81, -.87), new V2(-2.67, -.91), new V2(-1.89, -.91) },
                       .054, -.49, -.432, bracket));
            Add(Ribbon(new[] { new V2(1.21, -.91), new V2(2.03, -.91), new V2(3.38, -.89) },
                       .054, -.49, -.432, bracket));
        }

        private Material FinishFor(string value, Finish finish) => finishes.Get(Hex(value), finish);

        private static Material Shadow(byte alpha)
        {
            var gradient = new RadialGradientBrush();
            gradient.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, 25, 6, 18), 0));
            gradient.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha * .53), 25, 6, 18), .69));
            gradient.GradientStops.Add(new GradientStop(Color.FromArgb(0, 25, 6, 18), 1));
            var material = new DiffuseMaterial(gradient);
            material.Freeze();
            return material;
        }

        private void BatchStaticFixtures()
        {
            // Opaque pieces can share a draw call. Keep translucent shadows and animated lamps in display order.
            var batches = new Dictionary<Material, List<GeometryModel3D>>();
            foreach (Model3D item in world.Children)
            {
                if (!(item is GeometryModel3D model) || !model.IsFrozen ||
                    !(model.Geometry is MeshGeometry3D mesh) || mesh.Normals.Count != 0 ||
                    !(model.Material is MaterialGroup || model.Material is DiffuseMaterial flat &&
                      flat.Brush is SolidColorBrush brush && brush.Color.A == 255))
                    continue;

                if (!batches.TryGetValue(model.Material, out List<GeometryModel3D> batch))
                {
                    batch = new List<GeometryModel3D>();
                    batches.Add(model.Material, batch);
                }
                batch.Add(model);
            }

            foreach (var batch in batches.Values)
            {
                if (batch.Count < 2)
                    continue;

                var combined = new MeshGeometry3D();
                foreach (GeometryModel3D model in batch)
                {
                    var mesh = (MeshGeometry3D)model.Geometry;
                    int offset = combined.Positions.Count;
                    foreach (Point3D position in mesh.Positions)
                        combined.Positions.Add(position);
                    foreach (Point uv in mesh.TextureCoordinates)
                        combined.TextureCoordinates.Add(uv);
                    foreach (int index in mesh.TriangleIndices)
                        combined.TriangleIndices.Add(offset + index);
                }

                int first = world.Children.IndexOf(batch[0]);
                foreach (GeometryModel3D model in batch)
                    world.Children.Remove(model);
                world.Children.Insert(first, Model(combined, batch[0].Material));
            }
        }

        private void Add(Model3D model) => world.Children.Add(model);
        private static Point3D Point(V2 v, double height) => new Point3D(v.X, height, -v.Depth);
        private static Color Hex(string value) => (Color)ColorConverter.ConvertFromString(value);
        private Material Paint(string value) => Paint(Hex(value));

        private Material Paint(Color color)
        {
            if (!paints.TryGetValue(color, out Material material))
            {
                material = new DiffuseMaterial(new SolidColorBrush(color));
                material.Freeze();
                paints.Add(color, material);
            }
            return material;
        }
        private static Material Pearlescent(Color body, Color specular, double power)
        {
            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(new SolidColorBrush(body)));
            material.Children.Add(new SpecularMaterial(new SolidColorBrush(specular), power));
            material.Freeze();
            return material;
        }

        private static Material Glow(Color color, double intensity)
        {
            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            material.Children.Add(new EmissiveMaterial(new SolidColorBrush(Mix(Colors.Black, color, intensity))));
            material.Freeze();
            return material;
        }

        private static Color Mix(Color first, Color second, double amount)
        {
            byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
            return Color.FromRgb(Channel(first.R, second.R), Channel(first.G, second.G), Channel(first.B, second.B));
        }

        private static V2[] Ellipse(V2 center, double xRadius, double depthRadius, int count = 40, bool close = false)
        {
            return Enumerable.Range(0, close ? count + 1 : count).Select(index =>
            {
                double angle = 2 * Math.PI * index / count;
                return center + new V2(Math.Cos(angle) * xRadius, Math.Sin(angle) * depthRadius);
            }).ToArray();
        }

        private static V2[] Rounded(double left, double right, double front, double back, double radius)
        {
            var points = new List<V2>();
            V2[] centers =
            {
                new V2(right - radius, back - radius), new V2(left + radius, back - radius),
                new V2(left + radius, front + radius), new V2(right - radius, front + radius)
            };
            for (int corner = 0; corner < 4; corner++)
            {
                for (int step = 0; step <= 7; step++)
                {
                    double angle = (corner + step / 7.0) * Math.PI / 2;
                    points.Add(centers[corner] + new V2(Math.Cos(angle), Math.Sin(angle)) * radius);
                }
            }
            return points.ToArray();
        }

        private static GeometryModel3D Cylinder(V2 center, double radius, double bottom, double top, Material mat)
            => Prism(Ellipse(center, radius, radius, 32), bottom, top, mat);

        private static GeometryModel3D Segment(V2 a, V2 b, double width, double bottom, double top, Material mat, double boardUv = 0)
            => Ribbon(new[] { a, b }, width, bottom, top, mat, boardUv);

        private static GeometryModel3D Ribbon(IReadOnlyList<V2> points, double width, double bottom, double top, Material mat, double boardUv = 0)
        {
            bool closed = (points[0] - points[points.Count - 1]).LengthSquared < .00000001;
            var left = new V2[points.Count];
            var right = new V2[points.Count];
            for (int index = 0; index < points.Count; index++)
            {
                V2 previous = index == 0 && closed ? points[points.Count - 2] : points[Math.Max(0, index - 1)];
                V2 next = index == points.Count - 1 && closed ? points[1] : points[Math.Min(points.Count - 1, index + 1)];
                V2 tangent = next - previous;
                var offset = new V2(-tangent.Depth, tangent.X) * (.5 * width / Math.Sqrt(tangent.LengthSquared));
                left[index] = points[index] + offset;
                right[index] = points[index] - offset;
            }

            var mesh = new MeshGeometry3D();
            for (int index = 0; index < points.Count - 1; index++)
            {
                int next = index + 1;
                Quad(mesh, Point(right[index], top), Point(right[next], top), Point(left[next], top), Point(left[index], top));
                Quad(mesh, Point(right[index], bottom), Point(right[next], bottom), Point(right[next], top), Point(right[index], top));
                Quad(mesh, Point(left[next], bottom), Point(left[index], bottom), Point(left[index], top), Point(left[next], top));
            }

            if (!closed)
            {
                Quad(mesh, Point(left[0], bottom), Point(right[0], bottom), Point(right[0], top), Point(left[0], top));
                int end = points.Count - 1;
                Quad(mesh, Point(right[end], bottom), Point(left[end], bottom), Point(left[end], top), Point(right[end], top));
            }
            return Model(mesh, mat, boardUv);
        }

        private static GeometryModel3D Prism(IReadOnlyList<V2> polygon, double bottom, double top, Material mat, double boardUv = 0)
        {
            var mesh = new MeshGeometry3D();
            for (int index = 1; index < polygon.Count - 1; index++)
                Triangle(mesh, Point(polygon[0], top), Point(polygon[index], top), Point(polygon[index + 1], top));

            for (int index = 0; index < polygon.Count; index++)
            {
                V2 a = polygon[index], b = polygon[(index + 1) % polygon.Count];
                Quad(mesh, Point(a, bottom), Point(b, bottom), Point(b, top), Point(a, top));
            }
            return Model(mesh, mat, boardUv);
        }

        private static GeometryModel3D Rod(V2 from, V2 to, double radius, double y, Material mat)
        {
            V2 direction = to - from;
            V2 side = new V2(-direction.Depth, direction.X) * (1 / Math.Sqrt(direction.LengthSquared));
            var mesh = new MeshGeometry3D();
            for (int index = 0; index < 24; index++)
            {
                double first = Math.PI * index / 12, second = Math.PI * (index + 1) / 12;
                Point3D End(V2 location, double angle) => Point(location + side * (Math.Cos(angle) * radius), y + Math.Sin(angle) * radius);
                Point3D a = End(from, first), b = End(from, second), c = End(to, first), d = End(to, second);
                Quad(mesh, a, b, d, c);
                Triangle(mesh, Point(from, y), b, a);
                Triangle(mesh, Point(to, y), c, d);
            }
            return Model(mesh, mat);
        }

        private static GeometryModel3D Sphere(Material mat, double radius)
        {
            const int extent = 32, bands = 18;
            var mesh = new MeshGeometry3D();
            for (int row = 0; row <= bands; row++)
            {
                double polar = Math.PI * row / bands;
                for (int index = 0; index <= extent; index++)
                {
                    double azimuth = 2 * Math.PI * index / extent;
                    var normal = new Vector3D(Math.Sin(polar) * Math.Cos(azimuth), Math.Cos(polar),
                                              Math.Sin(polar) * Math.Sin(azimuth));
                    mesh.Positions.Add(new Point3D(normal.X * radius, normal.Y * radius, normal.Z * radius));
                    mesh.Normals.Add(normal);
                    mesh.TextureCoordinates.Add(new Point(index / (double)extent, row / (double)bands));
                    if (row == 0 || index == 0)
                        continue;
                    int end = row * (extent + 1) + index;
                    mesh.TriangleIndices.Add(end - extent - 2);
                    mesh.TriangleIndices.Add(end - 1);
                    mesh.TriangleIndices.Add(end);
                    mesh.TriangleIndices.Add(end - extent - 2);
                    mesh.TriangleIndices.Add(end);
                    mesh.TriangleIndices.Add(end - extent - 1);
                }
            }
            return Model(mesh, mat);
        }

        private static GeometryModel3D Model(MeshGeometry3D mesh, Material mat, double boardUv = 0)
        {
            if (mesh.TextureCoordinates.Count == 0)
            {
                Rect3D bounds = mesh.Bounds;
                double width = Math.Max(.02, bounds.SizeX), height = Math.Max(.02, bounds.SizeY);
                double depth = Math.Max(.02, bounds.SizeZ);
                foreach (Point3D point in mesh.Positions)
                {
                    if (boardUv > 0)
                    {
                        mesh.TextureCoordinates.Add(new Point((point.X + 4.15 + boardUv) / (7.25 + 2 * boardUv), (point.Z + 12.77 + PinballGame.BackExtension) / (12.40 + PinballGame.BackExtension)));
                        continue;
                    }
                    double u = (point.X - bounds.X) / width;
                    double v = (point.Z - bounds.Z) / depth;
                    if (bounds.SizeZ < .31 && bounds.SizeY > .10)
                        v = (point.Y - bounds.Y) / height;
                    if (bounds.SizeX < .31 && bounds.SizeZ > .9)
                        u = (point.Z - bounds.Z) / depth;
                    mesh.TextureCoordinates.Add(new Point(u, v));
                }
            }
            mesh.Freeze();
            var geometry = new GeometryModel3D(mesh, mat) { BackMaterial = mat };
            // Freezing a model also freezes its material and any brushes it uses.
            if (mat.IsFrozen)
                geometry.Freeze();
            return geometry;
        }

        private static void Triangle(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c)
        {
            int index = mesh.Positions.Count;
            mesh.Positions.Add(a);
            mesh.Positions.Add(b);
            mesh.Positions.Add(c);
            mesh.TriangleIndices.Add(index);
            mesh.TriangleIndices.Add(index + 1);
            mesh.TriangleIndices.Add(index + 2);
        }

        private static void Quad(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c, Point3D d)
        {
            int index = mesh.Positions.Count;
            mesh.Positions.Add(a);
            mesh.Positions.Add(b);
            mesh.Positions.Add(c);
            mesh.Positions.Add(d);
            foreach (int vertex in new[] { 0, 1, 2, 0, 2, 3 })
                mesh.TriangleIndices.Add(index + vertex);
        }
    }
}

