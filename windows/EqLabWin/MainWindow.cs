using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EqLabWin
{
    /// <summary>화면 전체. 레이아웃은 코드로 구성하고, 상태는 EqEngine 만 거친다.</summary>
    sealed class MainWindow : Window
    {
        readonly SpectrumCapture capture = new SpectrumCapture();
        readonly DeviceCheck device = new DeviceCheck();
        readonly SpectrumView spectrum;
        readonly TextBlock statusText = new TextBlock();
        readonly TextBlock deviceText = new TextBlock();
        readonly Border statusBox = new Border();
        readonly StackPanel headerButtons = new StackPanel();
        readonly Border slidersHost = new Border();
        readonly List<TextBlock> gainText = new List<TextBlock>();
        readonly List<TextBlock> qText = new List<TextBlock>();
        readonly List<TextBlock> freqText = new List<TextBlock>();
        readonly WrapPanel presetPanel = new WrapPanel();
        readonly WrapPanel optionPanel = new WrapPanel();

        string lastPresetKey;
        string lastOptionKey;
        string lastStructKey;
        bool spectrumOn = true;

        public MainWindow()
        {
            Title = "EQ-LAB for Windows";
            Width = 1240;
            Height = 920;
            MinWidth = 1000;
            MinHeight = 760;
            Background = Theme.BgBrush;
            Foreground = Theme.TextBrush;
            FontFamily = Theme.Family;
            FontSize = 13;
            TitleBar.Attach(this);

            spectrum = new SpectrumView(capture) { MinHeight = 200 };

            // 스펙트럼 : 슬라이더 = 7 : 3 (슬라이더 줄이 너무 낮아지지 않게 최소 높이만 둔다)
            var root = new Grid { Margin = new Thickness(18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(7, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star), MinHeight = 150 });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid header = BuildHeader();
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            Grid.SetRow(spectrum, 1);
            spectrum.Margin = new Thickness(0, 14, 0, 0);
            root.Children.Add(spectrum);

            slidersHost.Margin = new Thickness(0, 12, 0, 0);
            Grid.SetRow(slidersHost, 2);
            root.Children.Add(slidersHost);

            presetPanel.Margin = new Thickness(0, 16, 0, 0);
            Grid.SetRow(presetPanel, 3);
            root.Children.Add(presetPanel);

            optionPanel.Margin = new Thickness(0, 4, 0, 0);
            Grid.SetRow(optionPanel, 4);
            root.Children.Add(optionPanel);

            Content = root;

            EqEngine.Changed += Refresh;
            EqEngine.StatusChanged += () => Dispatcher.BeginInvoke(new Action(UpdateStatus));
            device.Changed += () => Dispatcher.BeginInvoke(new Action(UpdateStatus));

            Refresh();
            UpdateStatus();

            Loaded += (s, e) =>
            {
                capture.Start();
                device.Start();
                ConnectCheck();
            };
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            device.Dispose();
            capture.Dispose();
            EqEngine.SaveNow();
        }

        // ---------- 만들기 ----------

        Grid BuildHeader()
        {
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new StackPanel();
            title.Children.Add(new TextBlock
            {
                Text = "EQ-LAB",
                FontSize = 24,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.AccentBrush
            });
            title.Children.Add(new TextBlock
            {
                Text = "Windows 이퀄라이저 · Equalizer APO 연동",
                Foreground = Theme.MutedBrush,
                Margin = new Thickness(0, 2, 0, 0)
            });
            title.Children.Add(new TextBlock
            {
                Text = "점 끌기: 게인 · 빈 곳 더블클릭: 대역 추가 · 우클릭: 추가한 대역 삭제 · 휠: 게인 · Ctrl+휠: Q(폭)",
                Foreground = Theme.MutedBrush,
                FontSize = 11,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetColumn(title, 0);
            header.Children.Add(title);

            statusText.TextWrapping = TextWrapping.Wrap;
            statusText.FontSize = 12;
            deviceText.TextWrapping = TextWrapping.Wrap;
            deviceText.FontSize = 12;
            deviceText.FontWeight = FontWeights.SemiBold;
            deviceText.Margin = new Thickness(0, 3, 0, 0);
            var statusPanel = new StackPanel();
            statusPanel.Children.Add(statusText);
            statusPanel.Children.Add(deviceText);
            statusBox.Child = statusPanel;
            ToolTipService.SetShowDuration(statusBox, 30000);
            // 다른 장치 목록은 말풍선을 열 때 새로 읽는다.
            statusBox.ToolTipOpening += (s, e) =>
                statusBox.ToolTip = DeviceCheck.Help(device.Current.State) + "\n\n출력 장치별 EQ 적용:\n" + device.ListText();
            statusBox.ToolTip = DeviceCheck.Help(ApoState.Unknown);
            statusBox.Padding = new Thickness(12, 7, 12, 7);
            statusBox.CornerRadius = new CornerRadius(10);
            statusBox.BorderThickness = new Thickness(1);
            statusBox.Background = Theme.SurfaceBrush;
            statusBox.MaxWidth = 380;
            statusBox.VerticalAlignment = VerticalAlignment.Center;
            statusBox.Margin = new Thickness(0, 0, 12, 0);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(statusBox);
            headerButtons.Orientation = Orientation.Horizontal;
            headerButtons.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(headerButtons);
            Grid.SetColumn(right, 1);
            header.Children.Add(right);
            return header;
        }

        /// <summary>대역 구성(추가·삭제)이 바뀔 때마다 슬라이더 줄을 새로 만든다.</summary>
        void BuildSliders()
        {
            gainText.Clear();
            qText.Clear();
            freqText.Clear();

            Band[] bs = EqEngine.Snapshot();
            var grid = new Grid();
            for (int i = 0; i < bs.Length; i++)
            {
                int idx = i;
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var col = new Grid { Background = Brushes.Transparent };
                col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var gt = new TextBlock
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold
                };
                Grid.SetRow(gt, 0);
                col.Children.Add(gt);
                gainText.Add(gt);

                var slider = new BandSlider(idx);
                Grid.SetRow(slider, 1);
                col.Children.Add(slider);

                var ft = new TextBlock
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                Grid.SetRow(ft, 2);
                col.Children.Add(ft);
                freqText.Add(ft);

                var qt = new TextBlock
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = Theme.MutedBrush,
                    FontSize = 11
                };
                Grid.SetRow(qt, 3);
                col.Children.Add(qt);
                qText.Add(qt);

                // 열 어디서든 휠로 게인, Ctrl+휠로 Q 를 바꾸고, 우클릭으로 추가한 대역을 지운다.
                col.MouseWheel += (s, e) =>
                {
                    EqEngine.Wheel(idx, e.Delta, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
                    e.Handled = true;
                };
                col.MouseRightButtonUp += (s, e) =>
                {
                    if (EqEngine.IsExtra(idx)) EqEngine.RemoveBand(idx);
                    else EqEngine.Notify("기본 대역은 지울 수 없어요");
                    e.Handled = true;
                };

                Grid.SetColumn(col, i);
                grid.Children.Add(col);
            }
            slidersHost.Child = grid;
        }

        static Border MakeChip(string text, bool selected, Action click, string tip, double bottom)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = selected ? Theme.OnAccentBrush : Theme.TextBrush,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border
            {
                Child = tb,
                Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(0, 0, 8, bottom),
                CornerRadius = new CornerRadius(16),
                Background = selected ? Theme.AccentBrush : Theme.SurfaceBrush,
                BorderBrush = selected ? Theme.AccentBrush : Theme.OutlineBrush,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            if (tip != null) b.ToolTip = tip;
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }

        // ---------- 갱신 ----------

        static string FormatGain(double g)
        {
            if (Math.Abs(g) < 0.05) return "0";
            return (g > 0 ? "+" : "") + g.ToString("0.0", CultureInfo.InvariantCulture);
        }

        void Refresh()
        {
            string skey = EqEngine.StructKey();
            if (skey != lastStructKey)
            {
                lastStructKey = skey;
                BuildSliders();
            }

            Band[] bs = EqEngine.Snapshot();
            int n = Math.Min(bs.Length, gainText.Count);
            for (int i = 0; i < n; i++)
            {
                double g = bs[i].Gain;
                gainText[i].Text = FormatGain(g);
                gainText[i].Foreground = g > 0.05 ? Theme.AccentBrush : (g < -0.05 ? Theme.CutTextBrush : Theme.MutedBrush);
                freqText[i].Text = SpectrumView.FreqText(bs[i].Freq);
                freqText[i].Foreground = bs[i].Extra ? Theme.ExtraBrush : Theme.MutedBrush;
                qText[i].Text = "Q " + bs[i].Q.ToString("0.#", CultureInfo.InvariantCulture);
                qText[i].Foreground = Theme.Frozen(Theme.BandwidthColor(bs[i].Q, bs[i].Extra));
            }

            string pkey = EqEngine.PresetKey();
            if (pkey != lastPresetKey)
            {
                lastPresetKey = pkey;
                BuildPresets();
            }

            string okey = EqEngine.On + "|" + EqEngine.AutoPreamp + "|" + EqEngine.Composite + "|" + spectrumOn
                          + "|" + EqEngine.CurrentPresetId + "|" + capture.PreferredName;
            if (okey != lastOptionKey)
            {
                lastOptionKey = okey;
                BuildOptions();
            }
        }

        void BuildPresets()
        {
            presetPanel.Children.Clear();
            string cur = EqEngine.CurrentPresetId;
            foreach (Preset p in EqEngine.AllPresets())
            {
                Preset pp = p;
                presetPanel.Children.Add(MakeChip(pp.Name, pp.Id == cur, () => EqEngine.SelectPreset(pp.Id), pp.Desc, 8));
            }
        }

        void BuildOptions()
        {
            string cur = EqEngine.CurrentPresetId;

            headerButtons.Children.Clear();
            headerButtons.Children.Add(MakeChip(EqEngine.On ? "EQ 켜짐" : "EQ 꺼짐", EqEngine.On,
                () => EqEngine.SetOn(!EqEngine.On), "EQ를 켜거나 꺼요 (꺼도 설정은 유지돼요)", 0));
            headerButtons.Children.Add(MakeChip("연결 설정", false, ConnectCheck,
                "Equalizer APO 와 이 앱을 연결해요", 0));
            headerButtons.Children.Add(MakeChip("진단 기록", false, ShowLog, "연결 상태와 오류 기록을 봐요", 0));

            optionPanel.Children.Clear();
            optionPanel.Children.Add(MakeChip("내 프리셋으로 저장", false, EqEngine.SaveCustom,
                "게인, Q, 추가한 대역을 함께 저장해요", 8));
            if (EqEngine.IsCustom(cur))
                optionPanel.Children.Add(MakeChip("선택한 프리셋 삭제", false, () => EqEngine.DeleteCustom(cur), null, 8));
            optionPanel.Children.Add(MakeChip("초기화", false, EqEngine.Reset, "모든 대역을 0dB, 기본 Q로 되돌리고 추가한 대역을 지워요", 8));
            optionPanel.Children.Add(MakeChip("클리핑 방지 (자동 프리앰프)", EqEngine.AutoPreamp,
                () => EqEngine.SetAutoPreamp(!EqEngine.AutoPreamp),
                "필터를 겹친 실제 최대 부스트만큼 전체 볼륨을 낮춰 소리 깨짐을 막아요", 8));
            optionPanel.Children.Add(MakeChip("스펙트럼 표시", spectrumOn, ToggleSpectrum, "재생 중인 소리를 분석해 막대로 보여요", 8));
            optionPanel.Children.Add(MakeChip("스펙트럼 장치: " + capture.PreferredName, false, CycleDevice,
                "자동은 소리가 나는 출력 장치를 따라가요. 누르면 장치를 하나씩 직접 골라요", 8));
            optionPanel.Children.Add(MakeChip(EqEngine.Composite ? "스펙트럼: EQ 곡선 더하기" : "스펙트럼: 캡처 그대로", false,
                () => EqEngine.SetComposite(!EqEngine.Composite),
                "막대가 EQ를 바꿔도 변하지 않으면 '더하기'로, 이중으로 움직이면 '캡처 그대로'로 두세요", 8));
        }

        void CycleDevice()
        {
            capture.CycleDevice();
            lastOptionKey = null;
            Refresh();
        }

        void ToggleSpectrum()
        {
            spectrumOn = !spectrumOn;
            if (spectrumOn) capture.Start();
            else capture.Stop();
            Refresh();
        }

        void UpdateStatus()
        {
            bool ok = EqEngine.StatusOk;
            statusText.Text = EqEngine.Status;
            statusText.Foreground = ok ? Theme.AccentBrush : Theme.WarnBrush;

            DeviceStatus d = device.Current;
            bool usable = d.State == ApoState.Usable;
            deviceText.Text = (usable ? "● " : "▲ ") + DeviceCheck.Label(d.State) + " · " + d.Name;
            deviceText.Foreground = usable ? Theme.AccentBrush : Theme.WarnBrush;
            statusBox.BorderBrush = ok && usable ? Theme.AccentBrush : Theme.WarnBrush;
        }

        // ---------- Equalizer APO 연결 ----------

        void ConnectCheck()
        {
            string detail;
            ApoWriter.Link link = ApoWriter.CheckLink(out detail);
            if (link == ApoWriter.Link.NotInstalled)
            {
                EqEngine.SetStatus(false, "Equalizer APO를 찾지 못했습니다. 설치 후 다시 실행해 주세요.");
                return;
            }
            if (link == ApoWriter.Link.Error)
            {
                EqEngine.SetStatus(false, "config.txt 를 읽지 못했습니다: " + detail);
                return;
            }
            if (link == ApoWriter.Link.NotIncluded)
            {
                MessageBoxResult r = MessageBox.Show(this,
                    "Equalizer APO 설정 파일(config.txt) 맨 아래에 'Include: eqlab.txt' 한 줄을 추가해 이 앱과 연결합니다.\n"
                    + "원본은 config.txt.eqlab.bak 으로 백업하고, 기존 필터는 건드리지 않습니다.\n\n진행할까요?",
                    "EQ-LAB 연결 설정", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes)
                {
                    EqEngine.SetStatus(false, "연결 안 됨 - 오른쪽 위 '연결 설정'을 눌러 주세요.");
                    return;
                }
                ApoResult res = ApoWriter.EnsureInclude();
                if (!res.Ok)
                {
                    EqEngine.SetStatus(false, res.Message);
                    return;
                }
            }
            EqEngine.ApplyNow();
        }

        void ShowLog()
        {
            string install = ApoWriter.FindInstall();
            string detail;
            string link = install == null ? "-" : ApoWriter.CheckLink(out detail).ToString();
            string text = "Equalizer APO 경로: " + (install ?? "찾지 못함") + "\r\n"
                          + "config.txt 연결: " + link + "\r\n"
                          + "현재 출력 장치: " + device.Current.Name + " · " + DeviceCheck.Label(device.Current.State) + "\r\n"
                          + "출력 장치별 EQ 적용:\r\n" + device.ListText() + "\r\n\r\n"
                          + "스펙트럼: " + capture.State + "\r\n"
                          + capture.Diagnostics() + "\r\n"
                          + "상태: " + EqEngine.Status + "\r\n\r\n"
                          + EqEngine.LogText();
            var box = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                Background = Theme.SurfaceBrush,
                Foreground = Theme.TextBrush,
                FontFamily = new FontFamily("Consolas, Malgun Gothic"),
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(14)
            };
            var w = new Window
            {
                Title = "진단 기록",
                Width = 680,
                Height = 440,
                Owner = this,
                Background = Theme.BgBrush,
                Content = box
            };
            TitleBar.Attach(w);
            w.ShowDialog();
        }
    }
}
