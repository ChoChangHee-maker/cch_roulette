using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GiftPinball
{
    public partial class MainWindow : Window
    {
        private const double PhysicsStep = 1.0 / 120;
        private const int PhysicsSubsteps = 2;
        private const double MinimumPower = .025;
        private readonly Random random = new Random();
        private readonly PinballGame game;
        private readonly PinballScene scene;
        private readonly SessionStore store;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly DispatcherTimer simulationTimer = new DispatcherTimer(DispatcherPriority.Normal);
        private readonly ImpactAudio impactAudio = new ImpactAudio();
        private double simulationTime;
        private double hitStop, hitCooldown;
        private TableGrade tableGrade;
        private int expensiveFrames, measuredFrames;
        private bool detailReduced;
        private readonly List<Confetti> confetti = new List<Confetti>();
        private DrawSession session;
        private TimeSpan? previousFrame;
        private double stepAccumulator;
        private double startY;
        private double power, lastShotPower;
        private bool pointerPull;
        private bool keyPull;
        private bool resultOpen;
        private double deviceCueUntil;
        private bool retryShot;
        private bool fullscreen;
        private WindowState restoreState;
        private WindowStyle restoreStyle;
        private ResizeMode restoreResizeMode;

        internal MainWindow(SessionStore store)
        {
            this.store = store;
            session = store.Load();
            game = new PinballGame(random, CreateBoard());
            InitializeComponent();
            Width = Math.Min(Width, Math.Max(MinWidth, SystemParameters.WorkArea.Width - 32));
            Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 28));
            scene = new PinballScene(TableView, game.Board);
            scene.Update(game, 0, !session.Complete, 0);
            game.Impact += OnImpact;
            game.RailReturned += OnRailReturned;
            PlayPanel.Focusable = true;
            simulationTimer.Interval = TimeSpan.FromMilliseconds(8);
            simulationTimer.Tick += PumpSimulation;
            Loaded += (sender, args) =>
            {
                PlayPanel.Focus();
                simulationTime = clock.Elapsed.TotalSeconds;
                simulationTimer.Start();
                InitializeGrade();
            };
            Closed += (sender, args) =>
            {
                simulationTimer.Stop();
                CompositionTarget.Rendering -= RenderFrame;
                impactAudio.Dispose();
            };
            TableFrame.SizeChanged += (sender, args) => ClipTableCorners();
            PowerTrack.SizeChanged += (sender, args) => UpdatePowerDisplay();
            CompositionTarget.Rendering += RenderFrame;
            RefreshSessionDisplay();
            RefreshPlayDisplay();
        }

        private bool Running => game.State == BallState.Rail || game.State == BallState.Playing || game.State == BallState.Warping || game.State == BallState.Draining;
        private bool Ready => game.State == BallState.Ready && session.CanDraw && !resultOpen
                              && SettingsScreen.Visibility != Visibility.Visible;

        private void RenderFrame(object sender, EventArgs args)
        {
            var frame = (RenderingEventArgs)args;
            double dt = previousFrame.HasValue
                ? PinballGame.Clamp((frame.RenderingTime - previousFrame.Value).TotalSeconds, 0, .085)
                : 0;
            previousFrame = frame.RenderingTime;
            if (dt <= 0)
                return;

            if (keyPull)
            {
                power = Math.Min(1, power + dt * 1.04);
                UpdatePowerDisplay();
            }

            bool ballVisible = Running || (game.State == BallState.Ready && !session.Complete);
            double blend = Running && hitStop <= 0 ? Math.Min(1, stepAccumulator / (PhysicsStep / PhysicsSubsteps)) : 1;
            scene.Update(game, power, ballVisible, dt, blend);
            EffectsLayer.TrackBall(scene, game);
            EffectsLayer.Advance(dt);
            TrackRenderBudget(dt);
            UpdateConfetti(dt);
            if (DeviceCue.Visibility == Visibility.Visible && clock.Elapsed.TotalSeconds >= deviceCueUntil)
                DeviceCue.Visibility = Visibility.Collapsed;
        }

        private void ClipTableCorners()
        {
            double width = TableFrame.ActualWidth, height = TableFrame.ActualHeight;
            const double radius = 16;
            if (width <= radius * 2 || height <= radius)
                return;

            var clip = new StreamGeometry();
            using (StreamGeometryContext path = clip.Open())
            {
                path.BeginFigure(new Point(radius, 0), true, true);
                path.LineTo(new Point(width - radius, 0), true, false);
                path.ArcTo(new Point(width, radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                path.LineTo(new Point(width, height), true, false);
                path.LineTo(new Point(0, height), true, false);
                path.LineTo(new Point(0, radius), true, false);
                path.ArcTo(new Point(radius, 0), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
            }
            clip.Freeze();
            TableFrame.Clip = clip;
        }
        private void InitializeGrade()
        {
            if ((RenderCapability.Tier >> 16) < 2 || !RenderCapability.IsPixelShaderVersionSupported(3, 0))
                return;

            tableGrade = new TableGrade();
            TableView.Effect = tableGrade;
            TableView.SizeChanged += (sender, args) => UpdateGradeSize();
            UpdateGradeSize();
        }

        private void UpdateGradeSize()
        {
            if (tableGrade == null)
                return;
            tableGrade.Texel = new Point(1 / Math.Max(1, TableView.ActualWidth), 1 / Math.Max(1, TableView.ActualHeight));
        }

        private void TrackRenderBudget(double dt)
        {
            if (!Running || detailReduced)
                return;
            if (dt > .025)
                expensiveFrames++;
            if (++measuredFrames < 65)
                return;
            bool overBudget = expensiveFrames > 12;
            measuredFrames = expensiveFrames = 0;
            if (!overBudget)
                return;

            if (tableGrade != null)
            {
                TableView.Effect = null;
                tableGrade = null;
            }
            else
            {
                EffectsLayer.ReduceDetail();
                RenderOptions.SetEdgeMode(TableView, EdgeMode.Aliased);
                detailReduced = true;
            }
        }

        private void PumpSimulation(object sender, EventArgs args)
        {
            double now = clock.Elapsed.TotalSeconds;
            double elapsed = now - simulationTime;
            simulationTime = now;
            AdvanceSimulation(elapsed);
        }

        private void AdvanceSimulation(double elapsed)
        {
            if (!Running)
            {
                stepAccumulator = 0;
                return;
            }

            BallState before = game.State;
            bool rollingBack = game.RollingBack;
            stepAccumulator += PinballGame.Clamp(elapsed, 0, .10);
            while (stepAccumulator >= PhysicsStep)
            {
                stepAccumulator -= PhysicsStep;
                hitCooldown = Math.Max(0, hitCooldown - PhysicsStep);
                if (hitStop > 0)
                {
                    hitStop = Math.Max(0, hitStop - PhysicsStep);
                    continue;
                }

                double slice = PhysicsStep / PhysicsSubsteps;
                for (int index = 0; index < PhysicsSubsteps; index++)
                    game.Step(slice);
                if (game.State == BallState.Finished && !resultOpen)
                    PublishResult();
            }
            if (!resultOpen && (game.State != before || game.RollingBack != rollingBack))
                RefreshPlayDisplay();
        }

        private void OnRailReturned()
        {
            retryShot = true;
            UpdatePowerDisplay();
            RefreshPlayDisplay();
        }
        private void OnImpact(PinballImpact impact)
        {
            scene.React(impact);
            EffectsLayer.Emit(scene, impact);
            impactAudio.Play(impact, clock.Elapsed);
            ShowDeviceCue(impact);
            if (hitCooldown <= 0 && impact.Impulse > 11 && impact.Kind != ContactKind.Spring
                && impact.Kind != ContactKind.PortalIn && impact.Kind != ContactKind.PortalOut && impact.Kind != ContactKind.ReturnPortal
                && impact.Kind != ContactKind.Unstick)
            {
                hitStop = PinballGame.Clamp((impact.Impulse - 8) * .0023, .012, .042);
                hitCooldown = .29;
            }
        }

        private void ShowDeviceCue(PinballImpact impact)
        {
            string cue = null;
            switch (impact.Kind)
            {
                case ContactKind.PortalIn: cue = "웜홀 진입"; break;
                case ContactKind.ReturnPortal: cue = "재진입 웜홀"; break;
                case ContactKind.Capture: cue = "번호 구멍 도착"; break;
                case ContactKind.PortalOut: cue = "웜홀 탈출"; break;
                case ContactKind.Booster: cue = "가속 패드"; break;
                case ContactKind.Magnet: cue = "자석 방향 전환"; break;
                case ContactKind.Unstick: cue = "끼인 공을 위로 튕겼어요"; break;
                case ContactKind.Spinner when impact.Impulse > 3.5: cue = "회전 장애물 충돌"; break;
                case ContactKind.Slingshot when impact.Impulse > 3.5: cue = "슬링샷 반동"; break;
            }
            if (cue == null)
                return;
            DeviceCueText.Text = cue;
            DeviceCue.Visibility = Visibility.Visible;
            deviceCueUntil = clock.Elapsed.TotalSeconds + 1.28;
        }
        private void ToggleAudio(object sender, RoutedEventArgs e)
        {
            impactAudio.Enabled = !impactAudio.Enabled;
            SoundButton.Content = impactAudio.Enabled ? "효과음 켬" : "효과음 끔";
        }

        private void StartPull(object sender, MouseButtonEventArgs e)
        {
            if (!Ready || keyPull || pointerPull)
                return;

            PlayPanel.Focus();
            startY = e.GetPosition(Root).Y;
            pointerPull = Mouse.Capture(PlayPanel);
            UpdatePowerDisplay();
            RefreshPlayDisplay();
            e.Handled = true;
        }

        private void DragPull(object sender, MouseEventArgs e)
        {
            if (!pointerPull)
                return;

            double travel = Math.Max(105, Math.Min(TableFrame.ActualHeight * .25, 160));
            power = PinballGame.Clamp((e.GetPosition(Root).Y - startY) / travel, 0, 1);
            UpdatePowerDisplay();
            e.Handled = true;
        }

        private void ReleasePull(object sender, MouseButtonEventArgs e)
        {
            if (!pointerPull)
                return;

            pointerPull = false;
            PlayPanel.ReleaseMouseCapture();
            LaunchIfCharged();
            e.Handled = true;
        }

        private void LostPull(object sender, MouseEventArgs e)
        {
            if (!pointerPull)
                return;
            pointerPull = false;
            power = 0;
            UpdatePowerDisplay();
            RefreshPlayDisplay();
        }

        private void LaunchIfCharged()
        {
            if (Ready && power >= MinimumPower)
            {
                stepAccumulator = 0;
                hitStop = hitCooldown = 0;
                simulationTime = clock.Elapsed.TotalSeconds;
                retryShot = false;
                lastShotPower = power;
                game.Launch(power);
            }

            power = 0;
            UpdatePowerDisplay();
            RefreshPlayDisplay();
        }

        private void OnDeactivated(object sender, EventArgs e)
        {
            if (pointerPull || keyPull)
            {
                pointerPull = keyPull = false;
                if (Mouse.Captured == PlayPanel)
                    PlayPanel.ReleaseMouseCapture();
                power = 0;
                UpdatePowerDisplay();
                RefreshPlayDisplay();
            }
        }

        private void UpdatePowerDisplay()
        {
            bool showLast = Running || resultOpen || (retryShot && !pointerPull && !keyPull);
            double meter = showLast ? lastShotPower : power;
            PowerCaption.Text = showLast ? "직전 발사" : "발사 세기";
            PowerLabel.Text = Math.Round(meter * 100).ToString(CultureInfo.InvariantCulture) + "%";
            PowerFill.Width = PowerTrack.ActualWidth * meter;
        }

        private void PublishResult()
        {
            if (!session.CanDraw || resultOpen)
                return;

            int player = session.PlayerAt(session.Drawn.Count);
            if (!game.CapturedGift.HasValue)
                return;
            int winner = game.CapturedGift.Value;
            session.ClaimGift(winner);
            resultOpen = true;
            SaveSession();
            RefreshSessionDisplay();
            ResultCaption.Text = $"{player}번 참가자가 뽑은 선물";
            ResultNumber.Text = winner.ToString(CultureInfo.InvariantCulture);
            ResultCount.Text = session.Complete ? "모든 추첨이 끝났습니다"
                : $"당첨 {session.Drawn.Count} / {session.PrizeCount}";
            ResultAction.Content = session.Complete ? "결과 닫기" : "다음 참가자";
            ResultCard.Visibility = Visibility.Visible;
            ResultAction.Focus();
            StartConfetti();
            RefreshPlayDisplay();
        }

        private void AdvanceRound(object sender, RoutedEventArgs e)
        {
            if (resultOpen)
                ResetBoard();
        }

        private void ResetBoard()
        {
            resultOpen = false;
            ResultCard.Visibility = Visibility.Collapsed;
            DeviceCue.Visibility = Visibility.Collapsed;
            confetti.Clear();
            ConfettiLayer.Children.Clear();
            game.Reset();
            lastShotPower = 0;
            retryShot = false;
            UpdatePowerDisplay();
            stepAccumulator = 0;
            RefreshPlayDisplay();
            PlayPanel.Focus();
        }

        private void RefreshPlayDisplay()
        {
            if (resultOpen)
            {
                StageLabel.Text = session.Complete ? "선물 교환 완료" : $"{session.PlayerAt(session.Drawn.Count - 1)}번 참가자 결과";
                LaunchTitle.Text = session.Complete ? "모든 추첨이 끝났습니다" : "다음 참가자에게 발사 차례를 넘기세요";
            }
            else if (session.Complete)
            {
                StageLabel.Text = "선물 교환 완료";
                LaunchTitle.Text = "새 추첨으로 다시 시작할 수 있어요";
            }
            else if (Running)
            {
                StageLabel.Text = $"{session.PlayerAt(session.Drawn.Count)}번 참가자 진행 중";
                LaunchTitle.Text = game.RollingBack ? "공이 발사대로 돌아오는 중"
                    : game.State == BallState.Rail ? "발사로 끝을 넘으면 추첨이 시작돼요"
                    : game.State == BallState.Warping ? "공이 웜홀을 통과하는 중"
                    : "공이 들어간 번호 구멍이 당첨돼요";
            }
            else if (!session.CanDraw)
            {
                StageLabel.Text = "추첨 설정 확인";
                LaunchTitle.Text = session.PoolCanStart ? "자기 번호를 제외하려면 새 추첨을 시작하세요"
                    : "추첨 설정에서 다른 선물 번호를 등록하세요";
            }
            else
            {
                StageLabel.Text = $"{session.PlayerAt(session.Drawn.Count)}번 참가자 차례  ·  {session.Drawn.Count + 1} / {session.PrizeCount}";
                LaunchTitle.Text = pointerPull || keyPull ? "놓으면 공이 발사돼요"
                    : retryShot ? "발사 세기가 부족했어요. 같은 참가자가 다시 당겨 주세요."
                    : "손잡이를 아래로 당겨 발사";
            }

            SettingsButton.IsEnabled = !Running && !resultOpen;
            RepositionButton.IsEnabled = Ready && !pointerPull && !keyPull;
            ResetButton.IsEnabled = !Running && !resultOpen && session.PoolCanStart
                && (session.Drawn.Count > 0 || session.PresetOwnGift);
            TableFrame.Cursor = Ready ? (pointerPull ? Cursors.SizeNS : Cursors.Hand) : Cursors.Arrow;
        }

        private void RefreshSessionDisplay()
        {
            LatestWinner.Text = session.Drawn.Count == 0 ? "—" : session.Drawn.Last().ToString(CultureInfo.InvariantCulture);
            ParticipantLabel.Text = $"{session.Participants}명";
            PrizeLabel.Text = session.Complete ? "완료" : $"{session.PlayerAt(session.Drawn.Count)}번";
            HistoryCount.Text = $"{session.Drawn.Count} / {session.PrizeCount}";
            ModeLabel.Text = session.UsesPreset ? "지정 순서에 맞는 구멍만 열려요" : "닫힌 구멍과 자기 번호는 웜홀로 돌아가요";
            int[] eligible = session.EligibleGifts().ToArray();
            game.ConfigureTurn(eligible);
            EffectsLayer.SetPockets(scene, session.Drawn, eligible);
            HistoryItems.ItemsSource = session.Drawn.Select((gift, index) => $"{session.PlayerAt(index)}번 → {gift}번").ToArray();
            EmptyHistory.Visibility = session.Drawn.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            HistoryScroll.Dispatcher.BeginInvoke(new Action(HistoryScroll.ScrollToEnd),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private BoardLayout CreateBoard() => new BoardLayout(session.GiftPool, session.BoardSeed, session.DeviceSeed);

        private void RebuildBoard()
        {
            BoardLayout board = CreateBoard();
            game.SetBoard(board);
            scene.Rebuild(board);
            scene.Update(game, 0, !session.Complete, 0);
            ResetBoard();
            RefreshSessionDisplay();
        }

        private void RepositionDevices(object sender, RoutedEventArgs e)
        {
            if (!Ready || pointerPull || keyPull)
                return;

            session.DeviceSeed = random.Next(1, int.MaxValue);
            RebuildBoard();
            SaveSession();
            DeviceCueText.Text = "장치를 새로 배치했어요";
            DeviceCue.Visibility = Visibility.Visible;
            deviceCueUntil = clock.Elapsed.TotalSeconds + 1.5;
        }
        private void OpenSettings(object sender, RoutedEventArgs e)
        {
            if (Running || resultOpen)
                return;

            ParticipantsInput.Text = session.Participants.ToString(CultureInfo.InvariantCulture);
            PlayerNumbersInput.Text = string.Join(", ", session.PlayerNumbers ?? new List<int>());
            IReadOnlyList<int> gifts = session.GiftNumbers ?? (session.Preset.Count == session.Participants ? session.Preset : null);
            GiftNumbersInput.Text = gifts == null ? "" : string.Join(", ", gifts);
            PresetCheck.IsChecked = session.Preset.Count == session.Participants;
            SettingsError.Visibility = Visibility.Collapsed;
            SettingsScreen.Visibility = Visibility.Visible;
            ParticipantsInput.Focus();
            ParticipantsInput.SelectAll();
        }

        private void CloseSettings(object sender, RoutedEventArgs e)
        {
            SettingsScreen.Visibility = Visibility.Collapsed;
            PlayPanel.Focus();
        }

        private void ApplySettings(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(ParticipantsInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int participants)
                || participants < 1 || participants > DrawSession.MaximumParticipants)
            {
                ShowSettingsError("참여 인원은 1~999 사이의 숫자로 입력하세요.", ParticipantsInput);
                return;
            }

            if (!TryReadNumbers(PlayerNumbersInput, "참여 번호", participants, out List<int> players)
                || !TryReadNumbers(GiftNumbersInput, "선물 번호", participants, out List<int> gifts))
                return;

            var next = new DrawSession
            {
                Participants = participants, PrizeCount = participants,
                PlayerNumbers = players.Count == 0 ? null : players,
                GiftNumbers = gifts.Count == 0 ? null : gifts
            };
            if (PresetCheck.IsChecked == true)
                next.Preset.AddRange(next.GiftPool);

            if (!next.PoolCanStart)
            {
                ShowSettingsError("한 명이 추첨할 때는 참여 번호와 다른 선물 번호가 필요합니다.", GiftNumbersInput);
                return;
            }
            if (next.PresetOwnGift)
            {
                ShowSettingsError("지정 순서에 자기 번호가 있습니다. 선물 순서를 바꾸거나 무작위 추첨을 선택하세요.", GiftNumbersInput);
                return;
            }

            if (participants == session.Participants && session.PrizeCount == participants
                && next.PlayerOrder.SequenceEqual(session.PlayerOrder) && next.GiftPool.SequenceEqual(session.GiftPool)
                && next.Preset.SequenceEqual(session.Preset))
            {
                CloseSettings(null, null);
                return;
            }

            if (session.Drawn.Count > 0 && !ConfirmReset("설정을 바꾸면 지금까지 뽑은 기록을 초기화합니다. 계속할까요?"))
                return;

            next.BoardSeed = random.Next(1, int.MaxValue);
            next.DeviceSeed = random.Next(1, int.MaxValue);
            session = next;
            CloseSettings(null, null);
            RebuildBoard();
            SaveSession();
        }

        private bool TryReadNumbers(TextBox field, string label, int participants, out List<int> numbers)
        {
            numbers = new List<int>();
            char[] separators = { ',', ' ', '\r', '\n', '\t' };
            var used = new HashSet<int>();
            foreach (string entry in field.Text.Split(separators, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    || number < 1 || number > DrawSession.MaximumParticipants || !used.Add(number))
                {
                    ShowSettingsError($"{label}는 1~999 사이의 서로 다른 숫자로 입력하세요.", field);
                    return false;
                }
                numbers.Add(number);
            }

            if (numbers.Count != 0 && numbers.Count != participants)
            {
                ShowSettingsError($"{label}를 {participants}개 입력하거나 기본값을 쓰려면 비워두세요.", field);
                return false;
            }
            return true;
        }

        private void ShowSettingsError(string message, Control field)
        {
            SettingsError.Text = message;
            SettingsError.Visibility = Visibility.Visible;
            field.Focus();
        }

        private void ResetSession(object sender, RoutedEventArgs e)
        {
            bool invalidPreset = session.PresetOwnGift;
            if (Running || resultOpen || !session.PoolCanStart || (session.Drawn.Count == 0 && !invalidPreset))
                return;

            string message = invalidPreset
                ? "자기 번호가 포함된 지정 순서를 해제하고 새 무작위 추첨을 시작할까요?"
                : "현재 설정으로 새 추첨을 시작합니다. 이전 추첨 기록을 초기화할까요?";
            if (!ConfirmReset(message))
                return;

            session.Drawn.Clear();
            if (invalidPreset)
                session.Preset.Clear();
            session.BoardSeed = random.Next(1, int.MaxValue);
            session.DeviceSeed = random.Next(1, int.MaxValue);
            RebuildBoard();
            SaveSession();
        }
        private bool ConfirmReset(string message)
        {
            return MessageBox.Show(this, message, "새 추첨", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private void SaveSession()
        {
            try
            {
                store.Save(session);
                SaveWarning.Visibility = Visibility.Collapsed;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SerializationException)
            {
                SaveWarning.Text = "기록을 저장하지 못했습니다. 창을 닫기 전에 당첨 번호를 확인하세요.";
                SaveWarning.Visibility = Visibility.Visible;
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F11 || (e.Key == Key.Escape && fullscreen && SettingsScreen.Visibility != Visibility.Visible && !resultOpen))
            {
                if (!e.IsRepeat)
                    ToggleFullscreen(null, null);
                e.Handled = true;
                return;
            }

            if (SettingsScreen.Visibility == Visibility.Visible)
            {
                if (e.Key == Key.Escape)
                {
                    CloseSettings(null, null);
                    e.Handled = true;
                }
                return;
            }

            if (resultOpen)
            {
                if (e.Key == Key.Escape)
                {
                    ResetBoard();
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == Key.Space && Ready && !pointerPull && !(Keyboard.FocusedElement is Button))
            {
                if (!e.IsRepeat)
                {
                    keyPull = true;
                    power = 0;
                    RefreshPlayDisplay();
                }
                e.Handled = true;
            }
        }

        private void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && keyPull)
            {
                keyPull = false;
                LaunchIfCharged();
                e.Handled = true;
            }
        }

        private void ToggleFullscreen(object sender, RoutedEventArgs e)
        {
            if (!fullscreen)
            {
                restoreState = WindowState;
                restoreStyle = WindowStyle;
                restoreResizeMode = ResizeMode;
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowState = WindowState.Normal;
                WindowStyle = restoreStyle;
                ResizeMode = restoreResizeMode;
                WindowState = restoreState;
            }

            fullscreen = !fullscreen;
            FullscreenButton.Content = fullscreen ? "전체 화면 닫기" : "전체 화면";
        }

        private void StartConfetti()
        {
            var colors = new[] { "#FFB7DB", "#F558A1", "#FFD965", "#FFF6DC", "#FA8CB2" }
                .Select(hex => (Brush)new BrushConverter().ConvertFromString(hex)).ToArray();

            for (int index = 0; index < 57; index++)
            {
                bool left = index % 2 == 0;
                var rotation = new RotateTransform(random.Next(360));
                var bit = new Rectangle
                {
                    Width = 4 + random.NextDouble() * 6,
                    Height = 8 + random.NextDouble() * 8,
                    RadiusX = 1.5,
                    RadiusY = 1.5,
                    Fill = colors[index % colors.Length],
                    RenderTransform = rotation,
                    RenderTransformOrigin = new Point(.5, .5)
                };
                var piece = new Confetti
                {
                    Element = bit,
                    Rotation = rotation,
                    X = ConfettiLayer.ActualWidth * (left ? .17 : .83),
                    Y = ConfettiLayer.ActualHeight * .56,
                    VelocityX = (left ? 1 : -1) * (32 + random.NextDouble() * 235),
                    VelocityY = -165 - random.NextDouble() * 245,
                    Spin = -350 + random.NextDouble() * 700,
                    Life = 1.3 + random.NextDouble() * 1.35
                };
                Canvas.SetLeft(bit, piece.X);
                Canvas.SetTop(bit, piece.Y);
                confetti.Add(piece);
                ConfettiLayer.Children.Add(bit);
            }
        }

        private void UpdateConfetti(double dt)
        {
            for (int index = confetti.Count - 1; index >= 0; index--)
            {
                Confetti piece = confetti[index];
                piece.Life -= dt;
                if (piece.Life <= 0)
                {
                    ConfettiLayer.Children.Remove(piece.Element);
                    confetti.RemoveAt(index);
                    continue;
                }

                piece.VelocityY += 244 * dt;
                piece.X += piece.VelocityX * dt;
                piece.Y += piece.VelocityY * dt;
                piece.Rotation.Angle += piece.Spin * dt;
                piece.Element.Opacity = Math.Min(1, piece.Life * 2);
                Canvas.SetLeft(piece.Element, piece.X);
                Canvas.SetTop(piece.Element, piece.Y);
            }
        }

        private sealed class Confetti
        {
            public Rectangle Element;
            public RotateTransform Rotation;
            public double X, Y, VelocityX, VelocityY, Spin, Life;
        }
    }
}


