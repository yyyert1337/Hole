using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace HoleApp
{
    public enum DownloadMode
    {
        VideoMp4,
        AudioMp3,
        BestOriginal
    }

    public enum ItemState
    {
        Queued,
        Downloading,
        Processing,
        Done,
        Error,
        Cancelled
    }

    public class DownloadItem : INotifyPropertyChanged
    {
        private string _title;
        private string _statusText;
        private double _progress;
        private ItemState _state;
        private string _outputFile;

        public string Id { get; private set; }
        public string Url { get; private set; }
        public string Platform { get; private set; }
        public DownloadMode Mode { get; private set; }
        public string Quality { get; private set; }
        public Process ActiveProcess { get; set; }
        public CancellationTokenSource Cts { get; set; }

        public string Title
        {
            get { return _title; }
            set { _title = value; OnPropertyChanged("Title"); }
        }

        public string StatusText
        {
            get { return _statusText; }
            set { _statusText = value; OnPropertyChanged("StatusText"); }
        }

        public double Progress
        {
            get { return _progress; }
            set { _progress = value; OnPropertyChanged("Progress"); }
        }

        public ItemState State
        {
            get { return _state; }
            set
            {
                _state = value;
                OnPropertyChanged("State");
                OnPropertyChanged("ProgressBrush");
                OnPropertyChanged("CanRetry");
                OnPropertyChanged("CanOpen");
                OnPropertyChanged("CardCursor");
            }
        }

        public string OutputFile
        {
            get { return _outputFile; }
            set
            {
                _outputFile = value;
                OnPropertyChanged("OutputFile");
                OnPropertyChanged("CanOpen");
            }
        }

        public Brush ProgressBrush
        {
            get
            {
                if (State == ItemState.Error || State == ItemState.Cancelled) return CreateBrush("#71717A");
                if (State == ItemState.Done) return CreateBrush("#FFFFFF");
                if (State == ItemState.Processing) return CreateBrush("#A1A1AA");
                return CreateBrush("#E4E4E7");
            }
        }

        public Visibility CanRetry
        {
            get { return (State == ItemState.Error || State == ItemState.Cancelled) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility CanOpen
        {
            get { return State == ItemState.Done ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Cursor CardCursor
        {
            get { return State == ItemState.Done ? Cursors.Hand : Cursors.Arrow; }
        }

        public DownloadItem(string url, DownloadMode mode, string quality)
        {
            Id = Guid.NewGuid().ToString("N");
            Url = url;
            Mode = mode;
            Quality = quality;
            Title = url;
            StatusText = "В очереди";
            Progress = 0;
            State = ItemState.Queued;
            Platform = DetectPlatform(url);
        }

        private static string DetectPlatform(string url)
        {
            string lower = url.ToLowerInvariant();
            if (lower.Contains("tiktok.com")) return "TikTok";
            if (lower.Contains("soundcloud.com") || lower.Contains("on.soundcloud.com")) return "SoundCloud";
            if (lower.Contains("youtube.com") || lower.Contains("youtu.be")) return "YouTube";
            if (lower.Contains("instagram.com")) return "Instagram";
            if (lower.Contains("vk.com") || lower.Contains("vkvideo.ru")) return "VK";
            if (lower.Contains("twitch.tv")) return "Twitch";
            if (lower.Contains("twitter.com") || lower.Contains("x.com")) return "X";
            if (lower.Contains("reddit.com")) return "Reddit";
            if (lower.Contains("spotify.com")) return "Spotify";
            return "Web";
        }

        private static Brush CreateBrush(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }

    public class MainWindow : Window
    {
        private readonly string _baseDir;
        private readonly string _toolsDir;
        private readonly string _appDataDir;
        private readonly string _configPath;
        private string _downloadDir;
        private Task _toolsExtractTask;

        private TextBox _urlBox;
        private TextBlock _placeholderText;
        private Button _qualityBtn;
        private Grid _dropdownOverlay;
        private Border _dropdownCard;
        private bool _dropdownOpen;
        private Point _dragStart;
        private bool _isDraggingCard;
        private string _selectedQuality = "Макс";
        private RadioButton _rbVideo;
        private RadioButton _rbAudio;
        private RadioButton _rbOriginal;
        private Border _segIndicator;
        private TranslateTransform _segTransform;
        private Button _downloadBtn;
        private Button _updateBtn;
        private TextBlock _folderLabel;
        private TextBlock _emptyHint;
        private ItemsControl _queueList;
        private System.Windows.Forms.NotifyIcon _trayIcon;

        private static readonly FontFamily AppFont = CreateAppFont();

        private static FontFamily CreateAppFont()
        {
            try
            {
                string localFonts = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fonts");
                if (Directory.Exists(localFonts) && File.Exists(System.IO.Path.Combine(localFonts, "Montserrat-Regular.ttf")))
                    return new FontFamily(new Uri("file:///" + localFonts.Replace("\\", "/") + "/"), "./#Montserrat");

                string appDataFonts = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Hole", "fonts");
                EnsureEmbeddedFonts(appDataFonts);
                if (File.Exists(System.IO.Path.Combine(appDataFonts, "Montserrat-Regular.ttf")))
                    return new FontFamily(new Uri("file:///" + appDataFonts.Replace("\\", "/") + "/"), "./#Montserrat");
            }
            catch { }
            return new FontFamily("Montserrat, Segoe UI");
        }

        private static void EnsureEmbeddedFonts(string targetDir)
        {
            try
            {
                Directory.CreateDirectory(targetDir);
                string[] fonts = { "Montserrat-Regular.ttf", "Montserrat-Medium.ttf", "Montserrat-SemiBold.ttf" };
                var asm = Assembly.GetExecutingAssembly();
                foreach (var f in fonts)
                {
                    string outPath = System.IO.Path.Combine(targetDir, f);
                    if (File.Exists(outPath)) continue;
                    using (var s = asm.GetManifestResourceStream(f + ".gz"))
                    {
                        if (s == null) continue;
                        using (var gz = new GZipStream(s, CompressionMode.Decompress))
                        using (var fs = File.Create(outPath))
                            gz.CopyTo(fs);
                    }
                }
            }
            catch { }
        }

        [DllImport("user32.dll")]
        private static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private static readonly uint WM_SHOW_HOLE = RegisterWindowMessage("Hole_Show_Existing_Window");

        private readonly ObservableCollection<DownloadItem> _items = new ObservableCollection<DownloadItem>();
        private readonly SemaphoreSlim _concurrency = new SemaphoreSlim(2, 2);

        private static readonly Regex ProgressRegex = new Regex(@"\[download\]\s+(\d+(?:\.\d+)?)%\s+of\s+([^\s]+)(?:\s+at\s+([^\s]+))?(?:\s+ETA\s+([^\s]+))?", RegexOptions.Compiled);
        private static readonly Regex DestRegex = new Regex(@"\[(?:download|ExtractAudio|Merger)\]\s+(?:Destination:\s+|Merging formats into\s+""?|Deleting original file\s+)(.+?)(?:""|$)", RegexOptions.Compiled);
        private static readonly Regex UrlExtractRegex = new Regex(@"https?://[^\s<>""']+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public MainWindow()
        {
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _appDataDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hole");
            string localTools = System.IO.Path.Combine(_baseDir, "tools");
            _toolsDir = Directory.Exists(localTools) ? localTools : System.IO.Path.Combine(_appDataDir, "tools");
            _configPath = System.IO.Path.Combine(_appDataDir, "settings.txt");
            if (File.Exists(System.IO.Path.Combine(_baseDir, "settings.txt")))
                _configPath = System.IO.Path.Combine(_baseDir, "settings.txt");
            _downloadDir = LoadDownloadDir();
            _toolsExtractTask = Task.Run(() => EnsureEmbeddedTools());

            Title = "Hole";
            Width = 560;
            Height = 540;
            MinWidth = 460;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Hex("#0B0B0D");
            FontFamily = AppFont;
            AllowDrop = true;
            Resources.Add(typeof(ToolTip), CreateDarkToolTipStyle());

            string icoPath = System.IO.Path.Combine(_baseDir, "Hole.ico");
            if (File.Exists(icoPath))
            {
                try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(icoPath)); } catch { }
            }

            var chrome = new WindowChrome
            {
                CaptionHeight = 42,
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(1),
                ResizeBorderThickness = new Thickness(5),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(this, chrome);

            DragEnter += OnWindowDragOver;
            DragOver += OnWindowDragOver;
            Drop += OnWindowDrop;
            Closing += OnWindowClosing;
            Loaded += OnWindowLoaded;

            BuildUi();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var source = System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            if (source != null) source.AddHook(WndProcHook);
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == (int)WM_SHOW_HOLE)
            {
                RestoreFromTray();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            _urlBox.Focus();
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                EnsureDirectory(_downloadDir);
                InitTrayIcon();
            }));
        }

        private void InitTrayIcon()
        {
            if (_trayIcon != null) return;
            try
            {
                System.Drawing.Icon trayIco = null;
                string icoPath = System.IO.Path.Combine(_baseDir, "Hole.ico");
                if (File.Exists(icoPath))
                    trayIco = new System.Drawing.Icon(icoPath);
                else
                    trayIco = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);

                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.BackColor = System.Drawing.Color.FromArgb(20, 20, 23);
                menu.ForeColor = System.Drawing.Color.FromArgb(230, 230, 235);
                menu.ShowImageMargin = false;

                var openItem = new System.Windows.Forms.ToolStripMenuItem("Открыть Hole");
                openItem.Click += (s, e) => RestoreFromTray();

                var pasteItem = new System.Windows.Forms.ToolStripMenuItem("Вставить и скачать");
                pasteItem.Click += (s, e) =>
                {
                    try
                    {
                        if (Clipboard.ContainsText())
                        {
                            var urls = ExtractUrls(Clipboard.GetText().Trim());
                            if (urls.Count > 0)
                            {
                                RestoreFromTray();
                                EnqueueUrls(urls);
                            }
                        }
                    }
                    catch { }
                };

                var exitItem = new System.Windows.Forms.ToolStripMenuItem("Выход");
                exitItem.Click += (s, e) => { Close(); };

                menu.Items.Add(openItem);
                menu.Items.Add(pasteItem);
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                menu.Items.Add(exitItem);

                _trayIcon = new System.Windows.Forms.NotifyIcon
                {
                    Icon = trayIco,
                    Text = "Hole",
                    Visible = true,
                    ContextMenuStrip = menu
                };
                _trayIcon.MouseClick += (s, e) =>
                {
                    if (e.Button == System.Windows.Forms.MouseButtons.Left)
                        RestoreFromTray();
                };
            }
            catch { }
        }

        private void RestoreFromTray()
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Show();
            Activate();
            _urlBox.Focus();
        }

        private static void EnsureDirectory(string path)
        {
            try
            {
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
            }
            catch { }
        }

        private string GetDefaultDownloadDir()
        {
            return System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads",
                "Hole");
        }

        private void EnsureEmbeddedTools()
        {
            try
            {
                Directory.CreateDirectory(_toolsDir);
                string[] tools = { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe" };
                var asm = Assembly.GetExecutingAssembly();
                foreach (var t in tools)
                {
                    string outPath = System.IO.Path.Combine(_toolsDir, t);
                    if (File.Exists(outPath)) continue;
                    using (var s = asm.GetManifestResourceStream(t + ".gz"))
                    {
                        if (s == null) continue;
                        using (var gz = new GZipStream(s, CompressionMode.Decompress))
                        using (var fs = File.Create(outPath))
                            gz.CopyTo(fs);
                    }
                }
            }
            catch { }
        }

        private string LoadDownloadDir()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    string saved = File.ReadAllText(_configPath, Encoding.UTF8).Trim();
                    if (!string.IsNullOrEmpty(saved)) return saved;
                }
            }
            catch { }
            return GetDefaultDownloadDir();
        }

        private void SaveDownloadDir(string path)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(_configPath, path, Encoding.UTF8);
            }
            catch { }
        }

        private static Brush Hex(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        private static Color HexColor(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private void BuildUi()
        {
            var rootBorder = new Border
            {
                Background = Hex("#0B0B0D"),
                BorderBrush = Hex("#1F1F23"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(20, 14, 20, 16)
            };

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Input
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Controls
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Queue
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // --- 1. Header ---
            var header = new Grid { Height = 36, Margin = new Thickness(0, 0, 0, 16), Background = Brushes.Transparent };
            header.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            var titleTb = new TextBlock
            {
                Text = "Hole",
                Foreground = Hex("#FAFAFA"),
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                FontFamily = AppFont,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -2, 0, 0)
            };

            var winControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            WindowChrome.SetIsHitTestVisibleInChrome(winControls, true);

            _updateBtn = CreateIconButton("↻", "Обновить yt-dlp", 13);
            _updateBtn.Margin = new Thickness(0, 0, 6, 0);
            _updateBtn.Click += OnUpdateEngineClick;

            var minBtn = CreateIconButton("─", "Свернуть", 11);
            minBtn.Margin = new Thickness(0, 0, 4, 0);
            minBtn.Click += (s, e) => { WindowState = WindowState.Minimized; };

            var closeBtn = CreateIconButton("✕", "Закрыть", 11);
            closeBtn.Click += (s, e) => { Close(); };

            winControls.Children.Add(_updateBtn);
            winControls.Children.Add(minBtn);
            winControls.Children.Add(closeBtn);

            header.Children.Add(titleTb);
            header.Children.Add(winControls);
            Grid.SetRow(header, 0);
            rootGrid.Children.Add(header);

            // --- 2. Input Card ---
            var inputBorder = new Border
            {
                Background = Hex("#141417"),
                BorderBrush = Hex("#242429"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 7, 7, 7),
                Margin = new Thickness(0, 0, 0, 12)
            };

            var inputGrid = new Grid();
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _placeholderText = new TextBlock
            {
                Text = "Ссылка...",
                Foreground = Hex("#52525B"),
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                FontFamily = AppFont
            };

            _urlBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Hex("#FAFAFA"),
                CaretBrush = Hex("#FAFAFA"),
                FontSize = 13.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                AcceptsReturn = true,
                MaxHeight = 56,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = AppFont
            };
            _urlBox.TextChanged += (s, e) =>
            {
                _placeholderText.Visibility = string.IsNullOrEmpty(_urlBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            _urlBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    e.Handled = true;
                    StartFromInput();
                }
            };

            var textContainer = new Grid { VerticalAlignment = VerticalAlignment.Center, MinHeight = 28 };
            textContainer.Children.Add(_placeholderText);
            textContainer.Children.Add(_urlBox);
            Grid.SetColumn(textContainer, 0);

            var pasteBtn = CreateAnimatedButton("Вставить", 12, 32, 8, "#1F1F24", "#2A2A30", "#34343B", "#D4D4D8");
            pasteBtn.Padding = new Thickness(11, 0, 11, 0);
            pasteBtn.Margin = new Thickness(8, 0, 6, 0);
            pasteBtn.Click += (s, e) =>
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        string clip = Clipboard.GetText().Trim();
                        if (!string.IsNullOrEmpty(clip))
                        {
                            _urlBox.Text = clip;
                            _urlBox.CaretIndex = _urlBox.Text.Length;
                        }
                    }
                }
                catch { }
            };
            Grid.SetColumn(pasteBtn, 1);

            _downloadBtn = CreateAnimatedButton("Скачать", 12.5, 32, 8, "#FAFAFA", "#E4E4E7", "#D4D4D8", "#09090B");
            _downloadBtn.FontWeight = FontWeights.SemiBold;
            _downloadBtn.Padding = new Thickness(16, 0, 16, 0);
            _downloadBtn.Click += (s, e) => StartFromInput();
            Grid.SetColumn(_downloadBtn, 2);

            inputGrid.Children.Add(textContainer);
            inputGrid.Children.Add(pasteBtn);
            inputGrid.Children.Add(_downloadBtn);
            inputBorder.Child = inputGrid;
            Grid.SetRow(inputBorder, 1);
            rootGrid.Children.Add(inputBorder);

            // --- 3. Controls Row (Smooth Sliding Segmented Control) ---
            var controlsGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var modePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var segOuter = new Border
            {
                Background = Hex("#141417"),
                BorderBrush = Hex("#222226"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(3),
                Height = 30
            };

            var segGrid = new Grid();
            _segTransform = new TranslateTransform(0, 0);
            _segIndicator = new Border
            {
                Background = Hex("#2A2A30"),
                CornerRadius = new CornerRadius(5),
                Width = 50,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = _segTransform
            };

            var segButtons = new StackPanel { Orientation = Orientation.Horizontal };
            _rbVideo = CreateSegItem("MP4", true, 50);
            _rbAudio = CreateSegItem("MP3", false, 50);
            _rbOriginal = CreateSegItem("Оригинал", false, 80);

            _rbVideo.Checked += (s, e) => { AnimateSegment(0, 50); UpdateQualityVisibility(); };
            _rbAudio.Checked += (s, e) => { AnimateSegment(50, 50); UpdateQualityVisibility(); };
            _rbOriginal.Checked += (s, e) => { AnimateSegment(100, 80); UpdateQualityVisibility(); };

            segButtons.Children.Add(_rbVideo);
            segButtons.Children.Add(_rbAudio);
            segButtons.Children.Add(_rbOriginal);

            segGrid.Children.Add(_segIndicator);
            segGrid.Children.Add(segButtons);
            segOuter.Child = segGrid;
            modePanel.Children.Add(segOuter);

            _qualityBtn = CreateQualityDropdown();
            _qualityBtn.Margin = new Thickness(6, 0, 0, 0);
            modePanel.Children.Add(_qualityBtn);
            Grid.SetColumn(modePanel, 0);

            var pathPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _folderLabel = new TextBlock
            {
                Text = ShortenPath(_downloadDir),
                Foreground = Hex("#71717A"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = _downloadDir,
                Margin = new Thickness(0, 0, 6, 0)
            };
            _folderLabel.MouseEnter += (s, e) => _folderLabel.Foreground = Hex("#D4D4D8");
            _folderLabel.MouseLeave += (s, e) => _folderLabel.Foreground = Hex("#71717A");
            _folderLabel.MouseLeftButtonUp += (s, e) => OpenFolder(_downloadDir);

            var changeDirBtn = CreateAnimatedButton("Путь", 11.5, 26, 7, "#18181B", "#242429", "#2E2E34", "#A1A1AA");
            changeDirBtn.Padding = new Thickness(10, 0, 10, 0);
            changeDirBtn.Click += OnChangeFolderClick;

            pathPanel.Children.Add(_folderLabel);
            pathPanel.Children.Add(changeDirBtn);
            Grid.SetColumn(pathPanel, 1);

            controlsGrid.Children.Add(modePanel);
            controlsGrid.Children.Add(pathPanel);
            Grid.SetRow(controlsGrid, 2);
            rootGrid.Children.Add(controlsGrid);

            // --- 4. Queue List ---
            var queueContainer = new Grid();
            _emptyHint = new TextBlock
            {
                Text = "Перетащи ссылку сюда",
                Foreground = Hex("#2E2E34"),
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _queueList = new ItemsControl
            {
                ItemsSource = _items,
                ItemTemplate = CreateItemTemplate()
            };

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _queueList
            };
            scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), CreateDarkScrollBarStyle());

            queueContainer.Children.Add(_emptyHint);
            queueContainer.Children.Add(scroll);
            Grid.SetRow(queueContainer, 3);
            rootGrid.Children.Add(queueContainer);

            // --- 5. Minimal Footer ---
            var footer = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            var clearBtn = CreateAnimatedButton("Очистить", 11, 24, 6, "#141417", "#1F1F24", "#27272C", "#71717A");
            clearBtn.Padding = new Thickness(10, 0, 10, 0);
            clearBtn.HorizontalAlignment = HorizontalAlignment.Right;
            clearBtn.Click += (s, e) =>
            {
                var toRemove = _items.Where(x => x.State == ItemState.Done || x.State == ItemState.Error || x.State == ItemState.Cancelled).ToList();
                foreach (var it in toRemove) _items.Remove(it);
                UpdateEmptyHint();
            };
            footer.Children.Add(clearBtn);
            Grid.SetRow(footer, 4);
            rootGrid.Children.Add(footer);

            // --- 6. In-Window Dropdown Overlay ---
            BuildDropdownOverlay(rootGrid);

            rootBorder.Child = rootGrid;
            Content = rootBorder;
        }

        private void AnimateSegment(double targetX, double targetWidth)
        {
            if (_segTransform == null || _segIndicator == null) return;
            var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };
            var dur = TimeSpan.FromMilliseconds(280);
            var xAnim = new DoubleAnimation(targetX, dur) { EasingFunction = ease };
            var wAnim = new DoubleAnimation(targetWidth, dur) { EasingFunction = ease };
            _segTransform.BeginAnimation(TranslateTransform.XProperty, xAnim);
            _segIndicator.BeginAnimation(FrameworkElement.WidthProperty, wAnim);
        }

        private void UpdateQualityVisibility()
        {
            if (_qualityBtn == null) return;
            bool active = (_rbVideo != null && _rbVideo.IsChecked == true);
            _qualityBtn.IsEnabled = active;
            var anim = new DoubleAnimation(active ? 1.0 : 0.35, TimeSpan.FromMilliseconds(140));
            _qualityBtn.BeginAnimation(OpacityProperty, anim);
        }

        private void UpdateEmptyHint()
        {
            _emptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string ShortenPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path.Length <= 26) return path;
            string name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
            string parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path.TrimEnd('\\')));
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
                return parent + "\\" + name;
            return "..." + path.Substring(path.Length - 23);
        }

        private Button CreateIconButton(string text, string tooltip, double fontSize)
        {
            var btn = CreateAnimatedButton(text, fontSize, 26, 7, "#0B0B0D", "#1E1E22", "#27272C", "#A1A1AA");
            btn.Width = 28;
            btn.ToolTip = tooltip;
            return btn;
        }

        private Button CreateAnimatedButton(string text, double fontSize, double height, double radius, string normalHex, string hoverHex, string pressHex, string fgHex)
        {
            var btn = new Button
            {
                Content = text,
                Height = height,
                FontSize = fontSize,
                Foreground = Hex(fgHex),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                FontFamily = AppFont
            };

            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(HexColor(normalHex)));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            template.VisualTree = border;

            var enterAction = new BeginStoryboard { Storyboard = CreateColorStoryboard("bd", HexColor(hoverHex), 120) };
            var exitAction = new BeginStoryboard { Storyboard = CreateColorStoryboard("bd", HexColor(normalHex), 150) };
            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.EnterActions.Add(enterAction);
            hoverTrigger.ExitActions.Add(exitAction);
            template.Triggers.Add(hoverTrigger);

            var pressTrigger = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Hex(pressHex), "bd"));
            template.Triggers.Add(pressTrigger);

            btn.Template = template;
            return btn;
        }

        private static Storyboard CreateColorStoryboard(string targetName, Color toColor, int ms)
        {
            var sb = new Storyboard();
            var anim = new ColorAnimation(toColor, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTargetName(anim, targetName);
            Storyboard.SetTargetProperty(anim, new PropertyPath("(Border.Background).(SolidColorBrush.Color)"));
            sb.Children.Add(anim);
            return sb;
        }

        private RadioButton CreateSegItem(string text, bool isChecked, double width)
        {
            var rb = new RadioButton
            {
                Content = text,
                IsChecked = isChecked,
                GroupName = "Mode",
                Width = width,
                Height = 22,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                FontSize = 11.5,
                FontFamily = AppFont
            };

            var template = new ControlTemplate(typeof(RadioButton));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            template.VisualTree = border;

            var checkedTrigger = new Trigger { Property = RadioButton.IsCheckedProperty, Value = true };
            checkedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Hex("#FAFAFA")));
            template.Triggers.Add(checkedTrigger);

            var uncheckedTrigger = new Trigger { Property = RadioButton.IsCheckedProperty, Value = false };
            uncheckedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Hex("#71717A")));
            template.Triggers.Add(uncheckedTrigger);

            rb.Template = template;
            return rb;
        }

        private Button CreateQualityDropdown()
        {
            var btn = CreateAnimatedButton(_selectedQuality + " ▾", 11.5, 30, 7, "#141417", "#1F1F24", "#27272A", "#D4D4D8");
            btn.Width = 82;
            btn.Click += (s, e) =>
            {
                if (_dropdownOpen) CloseDropdown();
                else OpenDropdown();
            };
            return btn;
        }

        private void BuildDropdownOverlay(Grid rootGrid)
        {
            _dropdownOverlay = new Grid
            {
                Visibility = Visibility.Collapsed,
                Background = Brushes.Transparent
            };
            Grid.SetRowSpan(_dropdownOverlay, 5);
            _dropdownOverlay.MouseDown += (s, e) =>
            {
                if (e.OriginalSource == _dropdownOverlay) CloseDropdown();
            };

            _dropdownCard = new Border
            {
                Background = Hex("#141417"),
                BorderBrush = Hex("#27272A"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4),
                Width = 82,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = new Point(0.5, 0.0)
            };

            var stack = new StackPanel();
            string[] opts = { "Макс", "1080p", "720p", "480p" };
            foreach (var opt in opts)
            {
                string choice = opt;
                var itemBtn = CreateAnimatedButton(choice, 11.5, 26, 5, "#141417", "#27272A", "#323238", "#D4D4D8");
                itemBtn.HorizontalContentAlignment = HorizontalAlignment.Left;
                itemBtn.Padding = new Thickness(8, 0, 8, 0);
                itemBtn.Click += (s, e) =>
                {
                    _selectedQuality = choice;
                    _qualityBtn.Content = choice + " ▾";
                    CloseDropdown();
                };
                stack.Children.Add(itemBtn);
            }

            _dropdownCard.Child = stack;
            _dropdownOverlay.Children.Add(_dropdownCard);
            rootGrid.Children.Add(_dropdownOverlay);

            Deactivated += (s, e) => { if (_dropdownOpen) CloseDropdown(); };
        }

        private void OpenDropdown()
        {
            if (_dropdownOverlay == null || _dropdownCard == null || _qualityBtn == null) return;
            var rootGrid = _dropdownOverlay.Parent as Grid;
            if (rootGrid != null)
            {
                Point pos = _qualityBtn.TranslatePoint(new Point(0, _qualityBtn.ActualHeight + 4), rootGrid);
                _dropdownCard.Margin = new Thickness(pos.X, pos.Y, 0, 0);
            }

            _dropdownOpen = true;
            _dropdownOverlay.Visibility = Visibility.Visible;

            var tg = new TransformGroup();
            var st = new ScaleTransform(1.0, 0.82);
            var tt = new TranslateTransform(0, -6);
            tg.Children.Add(st);
            tg.Children.Add(tt);
            _dropdownCard.RenderTransform = tg;
            _dropdownCard.Opacity = 0;

            var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 };
            var dur = TimeSpan.FromMilliseconds(200);
            _dropdownCard.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.82, 1.0, dur) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6, 0, dur) { EasingFunction = ease });
        }

        private void CloseDropdown()
        {
            if (!_dropdownOpen || _dropdownOverlay == null || _dropdownCard == null) return;
            _dropdownOpen = false;

            var tg = _dropdownCard.RenderTransform as TransformGroup;
            var st = (tg != null && tg.Children.Count > 0) ? tg.Children[0] as ScaleTransform : null;
            var tt = (tg != null && tg.Children.Count > 1) ? tg.Children[1] as TranslateTransform : null;

            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var dur = TimeSpan.FromMilliseconds(140);
            var fade = new DoubleAnimation(0, dur) { EasingFunction = ease };
            fade.Completed += (s, e) =>
            {
                if (!_dropdownOpen) _dropdownOverlay.Visibility = Visibility.Collapsed;
            };
            _dropdownCard.BeginAnimation(UIElement.OpacityProperty, fade);
            if (st != null) st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.84, dur) { EasingFunction = ease });
            if (tt != null) tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-5, dur) { EasingFunction = ease });
        }

        private static ControlTemplate CreateFlatButtonTemplate(double radius, string normalHex, string hoverHex, string pressHex)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(HexColor(normalHex)));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            template.VisualTree = border;

            var enterAction = new BeginStoryboard { Storyboard = CreateColorStoryboard("bd", HexColor(hoverHex), 100) };
            var exitAction = new BeginStoryboard { Storyboard = CreateColorStoryboard("bd", HexColor(normalHex), 130) };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.EnterActions.Add(enterAction);
            hover.ExitActions.Add(exitAction);
            template.Triggers.Add(hover);

            var press = new Trigger { Property = Button.IsPressedProperty, Value = true };
            press.Setters.Add(new Setter(Border.BackgroundProperty, Hex(pressHex), "bd"));
            template.Triggers.Add(press);

            return template;
        }

        private static ControlTemplate CreateFlatProgressTemplate()
        {
            var tpl = new ControlTemplate(typeof(ProgressBar));
            var root = new FrameworkElementFactory(typeof(Grid));

            var track = new FrameworkElementFactory(typeof(Border));
            track.Name = "PART_Track";
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            track.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));

            var indicator = new FrameworkElementFactory(typeof(Border));
            indicator.Name = "PART_Indicator";
            indicator.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            indicator.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            indicator.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.ForegroundProperty));

            root.AppendChild(track);
            root.AppendChild(indicator);
            tpl.VisualTree = root;
            return tpl;
        }

        private static Style CreateDarkToolTipStyle()
        {
            var style = new Style(typeof(ToolTip));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Hex("#E4E4E7")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, AppFont));
            style.Setters.Add(new Setter(System.Windows.Controls.ToolTip.HasDropShadowProperty, true));

            var tpl = new ControlTemplate(typeof(ToolTip));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, Hex("#18181B"));
            bd.SetValue(Border.BorderBrushProperty, Hex("#2A2A30"));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetValue(Border.PaddingProperty, new Thickness(9, 5, 9, 5));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        private static Style CreateDarkScrollBarStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>" +
                "<Setter Property='Width' Value='6'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
                "<Track Name='PART_Track' IsDirectionReversed='True'>" +
                "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border CornerRadius='3' Background='#27272A' Margin='1,0,1,0'/>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private DataTemplate CreateItemTemplate()
        {
            var template = new DataTemplate(typeof(DownloadItem));

            var card = new FrameworkElementFactory(typeof(Border));
            card.SetValue(Border.BackgroundProperty, Hex("#141417"));
            card.SetValue(Border.BorderBrushProperty, Hex("#222226"));
            card.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            card.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            card.SetValue(Border.PaddingProperty, new Thickness(12, 10, 12, 10));
            card.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 8));
            card.SetBinding(FrameworkElement.CursorProperty, new Binding("CardCursor"));
            card.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(OnCardLoaded));
            card.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnCardMouseDown));
            card.AddHandler(UIElement.MouseMoveEvent, new MouseEventHandler(OnCardMouseMove));

            var stack = new FrameworkElementFactory(typeof(StackPanel));

            var topGrid = new FrameworkElementFactory(typeof(Grid));
            var col0 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col0.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            var col1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var col2 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            topGrid.AppendChild(col0);
            topGrid.AppendChild(col1);
            topGrid.AppendChild(col2);

            var badge = new FrameworkElementFactory(typeof(Border));
            badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            badge.SetValue(Border.PaddingProperty, new Thickness(7, 2, 7, 2));
            badge.SetValue(Border.MarginProperty, new Thickness(0, 0, 8, 0));
            badge.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            badge.SetValue(Border.BackgroundProperty, Hex("#222226"));
            var badgeText = new FrameworkElementFactory(typeof(TextBlock));
            badgeText.SetBinding(TextBlock.TextProperty, new Binding("Platform"));
            badgeText.SetValue(TextBlock.ForegroundProperty, Hex("#D4D4D8"));
            badgeText.SetValue(TextBlock.FontSizeProperty, 10.5);
            badgeText.SetValue(TextBlock.FontWeightProperty, FontWeights.Medium);
            badge.AppendChild(badgeText);
            badge.SetValue(Grid.ColumnProperty, 0);

            var titleTb = new FrameworkElementFactory(typeof(TextBlock));
            titleTb.SetBinding(TextBlock.TextProperty, new Binding("Title"));
            titleTb.SetValue(TextBlock.ForegroundProperty, Hex("#FAFAFA"));
            titleTb.SetValue(TextBlock.FontSizeProperty, 12.5);
            titleTb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            titleTb.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            titleTb.SetValue(Grid.ColumnProperty, 1);

            var actions = new FrameworkElementFactory(typeof(StackPanel));
            actions.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            actions.SetValue(Grid.ColumnProperty, 2);
            actions.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));

            var openBtn = new FrameworkElementFactory(typeof(Button));
            openBtn.SetValue(ContentControl.ContentProperty, "Открыть");
            openBtn.SetValue(FrameworkElement.ToolTipProperty, "Показать в папке");
            openBtn.SetValue(Control.FontSizeProperty, 10.5);
            openBtn.SetValue(Control.ForegroundProperty, Hex("#A1A1AA"));
            openBtn.SetValue(Control.BackgroundProperty, Hex("#1C1C21"));
            openBtn.SetValue(Control.PaddingProperty, new Thickness(8, 3, 8, 3));
            openBtn.SetValue(Control.MarginProperty, new Thickness(0, 0, 5, 0));
            openBtn.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            openBtn.SetValue(Control.CursorProperty, Cursors.Hand);
            openBtn.SetValue(FrameworkElement.FocusVisualStyleProperty, null);
            openBtn.SetValue(Control.TemplateProperty, CreateFlatButtonTemplate(6, "#1C1C21", "#27272D", "#323239"));
            openBtn.SetBinding(UIElement.VisibilityProperty, new Binding("CanOpen"));
            openBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnOpenItemClick));

            var retryBtn = new FrameworkElementFactory(typeof(Button));
            retryBtn.SetValue(ContentControl.ContentProperty, "↻");
            retryBtn.SetValue(FrameworkElement.ToolTipProperty, "Повторить");
            retryBtn.SetValue(Control.FontSizeProperty, 11.5);
            retryBtn.SetValue(Control.ForegroundProperty, Hex("#A1A1AA"));
            retryBtn.SetValue(Control.BackgroundProperty, Hex("#1C1C21"));
            retryBtn.SetValue(Control.PaddingProperty, new Thickness(7, 2, 7, 2));
            retryBtn.SetValue(Control.MarginProperty, new Thickness(0, 0, 5, 0));
            retryBtn.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            retryBtn.SetValue(Control.CursorProperty, Cursors.Hand);
            retryBtn.SetValue(FrameworkElement.FocusVisualStyleProperty, null);
            retryBtn.SetValue(Control.TemplateProperty, CreateFlatButtonTemplate(6, "#1C1C21", "#27272D", "#323239"));
            retryBtn.SetBinding(UIElement.VisibilityProperty, new Binding("CanRetry"));
            retryBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRetryItemClick));

            var removeBtn = new FrameworkElementFactory(typeof(Button));
            removeBtn.SetValue(ContentControl.ContentProperty, "✕");
            removeBtn.SetValue(Control.FontSizeProperty, 10.5);
            removeBtn.SetValue(Control.ForegroundProperty, Hex("#71717A"));
            removeBtn.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            removeBtn.SetValue(Control.PaddingProperty, new Thickness(5, 2, 5, 2));
            removeBtn.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            removeBtn.SetValue(Control.CursorProperty, Cursors.Hand);
            removeBtn.SetValue(FrameworkElement.FocusVisualStyleProperty, null);
            removeBtn.SetValue(Control.TemplateProperty, CreateFlatButtonTemplate(5, "#00000000", "#27272A", "#3F3F46"));
            removeBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRemoveItemClick));

            actions.AppendChild(openBtn);
            actions.AppendChild(retryBtn);
            actions.AppendChild(removeBtn);

            topGrid.AppendChild(badge);
            topGrid.AppendChild(titleTb);
            topGrid.AppendChild(actions);

            var pb = new FrameworkElementFactory(typeof(ProgressBar));
            pb.SetValue(FrameworkElement.HeightProperty, 3.0);
            pb.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 8, 0, 6));
            pb.SetValue(Control.BackgroundProperty, Hex("#242429"));
            pb.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            pb.SetValue(ProgressBar.MinimumProperty, 0.0);
            pb.SetValue(ProgressBar.MaximumProperty, 100.0);
            pb.SetValue(Control.TemplateProperty, CreateFlatProgressTemplate());
            pb.SetBinding(ProgressBar.ValueProperty, new Binding("Progress"));
            pb.SetBinding(Control.ForegroundProperty, new Binding("ProgressBrush"));

            var statusTb = new FrameworkElementFactory(typeof(TextBlock));
            statusTb.SetBinding(TextBlock.TextProperty, new Binding("StatusText"));
            statusTb.SetValue(TextBlock.ForegroundProperty, Hex("#71717A"));
            statusTb.SetValue(TextBlock.FontSizeProperty, 11.0);
            statusTb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

            stack.AppendChild(topGrid);
            stack.AppendChild(pb);
            stack.AppendChild(statusTb);
            card.AppendChild(stack);

            template.VisualTree = card;
            return template;
        }

        private void OnCardMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject))
            {
                _isDraggingCard = false;
                return;
            }
            _dragStart = e.GetPosition(null);
            _isDraggingCard = true;
        }

        private void OnCardMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDraggingCard || e.LeftButton != MouseButtonState.Pressed) return;
            Point pos = e.GetPosition(null);
            if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            _isDraggingCard = false;
            var border = sender as Border;
            var item = border != null ? border.DataContext as DownloadItem : null;
            if (item == null || item.State != ItemState.Done) return;
            if (string.IsNullOrEmpty(item.OutputFile) || !File.Exists(item.OutputFile)) return;

            var data = new DataObject(DataFormats.FileDrop, new string[] { item.OutputFile });
            DragDrop.DoDragDrop(border, data, DragDropEffects.Copy);
        }

        private static bool IsInsideButton(DependencyObject obj)
        {
            while (obj != null)
            {
                if (obj is Button) return true;
                obj = VisualTreeHelper.GetParent(obj);
            }
            return false;
        }

        private void OnCardLoaded(object sender, RoutedEventArgs e)
        {
            var border = sender as Border;
            if (border == null) return;
            var tt = new TranslateTransform(0, 8);
            border.RenderTransform = tt;
            border.Opacity = 0;

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            border.BeginAnimation(OpacityProperty, fade);
            tt.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text) || e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            string raw = "";
            if (e.Data.GetDataPresent(DataFormats.UnicodeText))
                raw = e.Data.GetData(DataFormats.UnicodeText) as string;
            else if (e.Data.GetDataPresent(DataFormats.Text))
                raw = e.Data.GetData(DataFormats.Text) as string;
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null)
                {
                    var sb = new StringBuilder();
                    foreach (var f in files)
                    {
                        if (File.Exists(f) && new FileInfo(f).Length < 1024 * 1024)
                            sb.AppendLine(File.ReadAllText(f, Encoding.UTF8));
                    }
                    raw = sb.ToString();
                }
            }

            if (!string.IsNullOrWhiteSpace(raw))
            {
                var urls = ExtractUrls(raw);
                if (urls.Count > 0)
                    EnqueueUrls(urls);
                else
                    _urlBox.Text = raw.Trim();
            }
        }

        private static List<string> ExtractUrls(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (Match m in UrlExtractRegex.Matches(text))
            {
                string u = m.Value.Trim().TrimEnd(',', ';', ')', ']');
                if (!list.Contains(u)) list.Add(u);
            }
            return list;
        }

        private void StartFromInput()
        {
            var urls = ExtractUrls(_urlBox.Text);
            if (urls.Count == 0) return;
            _urlBox.Clear();
            EnqueueUrls(urls);
        }

        private DownloadMode GetSelectedMode()
        {
            if (_rbAudio.IsChecked == true) return DownloadMode.AudioMp3;
            if (_rbOriginal.IsChecked == true) return DownloadMode.BestOriginal;
            return DownloadMode.VideoMp4;
        }

        private void EnqueueUrls(List<string> urls)
        {
            var mode = GetSelectedMode();
            var quality = _selectedQuality;

            foreach (var url in urls)
            {
                var item = new DownloadItem(url, mode, quality);
                _items.Insert(0, item);
                UpdateEmptyHint();
                Task.Run(() => ProcessDownloadAsync(item));
            }
        }

        private string FindTool(string exeName)
        {
            string local = System.IO.Path.Combine(_toolsDir, exeName);
            if (File.Exists(local)) return local;
            return exeName;
        }

        private async Task ProcessDownloadAsync(DownloadItem item)
        {
            var cts = new CancellationTokenSource();
            item.Cts = cts;

            try
            {
                await _concurrency.WaitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                if (_toolsExtractTask != null) await _toolsExtractTask;
                EnsureDirectory(_downloadDir);
                string ytDlp = FindTool("yt-dlp.exe");
                string ffmpeg = FindTool("ffmpeg.exe");

                Dispatcher.Invoke(() =>
                {
                    item.State = ItemState.Downloading;
                    item.StatusText = "Загрузка...";
                });

                TryFetchTitle(ytDlp, item);

                string args = BuildYtDlpArgs(item, ffmpeg);
                var psi = new ProcessStartInfo
                {
                    FileName = ytDlp,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                item.ActiveProcess = proc;

                var lastError = new StringBuilder();

                proc.OutputDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data)) ParseOutputLine(item, e.Data);
                };

                proc.ErrorDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data) && e.Data.Contains("ERROR:"))
                        lastError.AppendLine(e.Data);
                };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                while (!proc.HasExited)
                {
                    if (cts.Token.IsCancellationRequested)
                    {
                        try { proc.Kill(); } catch { }
                        Dispatcher.Invoke(() =>
                        {
                            item.State = ItemState.Cancelled;
                            item.StatusText = "Отменено";
                        });
                        return;
                    }
                    await Task.Delay(120);
                }

                if (proc.ExitCode == 0)
                {
                    Dispatcher.Invoke(() =>
                    {
                        item.Progress = 100;
                        item.State = ItemState.Done;
                        item.StatusText = "Готово";
                    });
                }
                else
                {
                    string errMsg = lastError.ToString().Trim().Replace("ERROR:", "").Trim();
                    if (string.IsNullOrEmpty(errMsg)) errMsg = "Ошибка (" + proc.ExitCode + ")";
                    if (errMsg.Length > 120) errMsg = errMsg.Substring(0, 120) + "...";

                    Dispatcher.Invoke(() =>
                    {
                        item.State = ItemState.Error;
                        item.StatusText = errMsg;
                    });
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    item.State = ItemState.Error;
                    item.StatusText = ex.Message;
                });
            }
            finally
            {
                item.ActiveProcess = null;
                _concurrency.Release();
            }
        }

        private void TryFetchTitle(string ytDlp, DownloadItem item)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = ytDlp,
                    Arguments = "--no-warnings --no-playlist --encoding utf-8 --get-title \"" + item.Url + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null && p.WaitForExit(8000))
                    {
                        string title = p.StandardOutput.ReadLine();
                        if (!string.IsNullOrWhiteSpace(title))
                            Dispatcher.Invoke(() => { item.Title = title.Trim(); });
                    }
                    else if (p != null && !p.HasExited)
                    {
                        try { p.Kill(); } catch { }
                    }
                }
            }
            catch { }
        }

        private string BuildYtDlpArgs(DownloadItem item, string ffmpegPath)
        {
            var sb = new StringBuilder();
            sb.Append("--newline --no-warnings --no-simulate --print \"after_move:HOLE_FILE:%(filepath)s\" --encoding utf-8 --windows-filenames ");

            string lower = item.Url.ToLowerInvariant();
            if (!lower.Contains("/sets/") && !lower.Contains("/playlist"))
                sb.Append("--no-playlist ");

            if (File.Exists(ffmpegPath))
                sb.Append("--ffmpeg-location \"").Append(System.IO.Path.GetDirectoryName(ffmpegPath)).Append("\" ");

            string outTemplate = System.IO.Path.Combine(_downloadDir, "%(title).120s [%(id)s].%(ext)s");
            sb.Append("-o \"").Append(outTemplate).Append("\" ");

            if (item.Mode == DownloadMode.AudioMp3)
            {
                sb.Append("-x --audio-format mp3 --audio-quality 0 --embed-thumbnail --add-metadata ");
            }
            else if (item.Mode == DownloadMode.VideoMp4)
            {
                string maxH = "";
                if (item.Quality == "1080p") maxH = "[height<=1080]";
                else if (item.Quality == "720p") maxH = "[height<=720]";
                else if (item.Quality == "480p") maxH = "[height<=480]";

                sb.Append("-f \"bv*").Append(maxH).Append("+ba/b").Append(maxH).Append("/b\" ");
                sb.Append("--merge-output-format mp4 ");
            }
            else
            {
                sb.Append("-f \"bv*+ba/b\" ");
            }

            sb.Append("\"").Append(item.Url).Append("\"");
            return sb.ToString();
        }

        private void ParseOutputLine(DownloadItem item, string line)
        {
            var m = ProgressRegex.Match(line);
            if (m.Success)
            {
                double pct;
                if (double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pct))
                {
                    string size = m.Groups[2].Value;
                    string speed = m.Groups[3].Success ? m.Groups[3].Value : "";
                    string status = string.Format("{0:0}% · {1}", pct, size);
                    if (!string.IsNullOrEmpty(speed)) status += " · " + speed;

                    Dispatcher.Invoke(() =>
                    {
                        item.State = ItemState.Downloading;
                        item.Progress = pct;
                        item.StatusText = status;
                    });
                }
                return;
            }

            if (line.StartsWith("HOLE_FILE:"))
            {
                string finalPath = line.Substring(10).Trim().Trim('"');
                if (!string.IsNullOrEmpty(finalPath))
                    Dispatcher.Invoke(() => { item.OutputFile = finalPath; });
                return;
            }

            if (line.Contains("[Merger]") || line.Contains("[ExtractAudio]") || line.Contains("[EmbedThumbnail]"))
            {
                Dispatcher.Invoke(() =>
                {
                    item.State = ItemState.Processing;
                    item.StatusText = "Сборка...";
                });
            }

            var dm = DestRegex.Match(line);
            if (dm.Success)
            {
                string path = dm.Groups[1].Value.Trim().Trim('"');
                if (!string.IsNullOrEmpty(path))
                    Dispatcher.Invoke(() => { item.OutputFile = path; });
            }
        }

        private void OnOpenItemClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var item = btn != null ? btn.DataContext as DownloadItem : null;
            if (item == null) return;

            if (!string.IsNullOrEmpty(item.OutputFile) && File.Exists(item.OutputFile))
                Process.Start("explorer.exe", "/select,\"" + item.OutputFile + "\"");
            else
                OpenFolder(_downloadDir);
        }

        private void OnRetryItemClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var item = btn != null ? btn.DataContext as DownloadItem : null;
            if (item == null) return;

            item.Progress = 0;
            item.State = ItemState.Queued;
            item.StatusText = "В очереди";
            Task.Run(() => ProcessDownloadAsync(item));
        }

        private void OnRemoveItemClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var item = btn != null ? btn.DataContext as DownloadItem : null;
            if (item == null) return;

            if (item.Cts != null) item.Cts.Cancel();
            if (item.ActiveProcess != null && !item.ActiveProcess.HasExited)
            {
                try { item.ActiveProcess.Kill(); } catch { }
            }
            _items.Remove(item);
            UpdateEmptyHint();
        }

        private static void OpenFolder(string path)
        {
            try
            {
                EnsureDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch { }
        }

        private void OnChangeFolderClick(object sender, RoutedEventArgs e)
        {
            string chosen = PickFolder(_downloadDir);
            if (!string.IsNullOrWhiteSpace(chosen))
            {
                _downloadDir = chosen;
                EnsureDirectory(_downloadDir);
                SaveDownloadDir(_downloadDir);
                _folderLabel.Text = ShortenPath(_downloadDir);
                _folderLabel.ToolTip = _downloadDir;
            }
        }

        private static string PickFolder(string currentPath)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Папка для скачивания";
                dlg.SelectedPath = currentPath;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    return dlg.SelectedPath;
            }
            return null;
        }

        private async void OnUpdateEngineClick(object sender, RoutedEventArgs e)
        {
            _updateBtn.IsEnabled = false;
            _updateBtn.Content = "…";
            try
            {
                string ytDlp = FindTool("yt-dlp.exe");
                await Task.Run(() =>
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ytDlp,
                        Arguments = "-U",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        if (p != null) p.WaitForExit(30000);
                    }
                });
            }
            catch { }
            finally
            {
                _updateBtn.IsEnabled = true;
                _updateBtn.Content = "↻";
            }
        }

        private void OnWindowClosing(object sender, CancelEventArgs e)
        {
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            foreach (var item in _items)
            {
                if (item.Cts != null) item.Cts.Cancel();
                if (item.ActiveProcess != null && !item.ActiveProcess.HasExited)
                {
                    try { item.ActiveProcess.Kill(); } catch { }
                }
            }
        }

        [STAThread]
        public static void Main()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Hole_SingleInstance_Mutex_v1", out createdNew))
            {
                if (!createdNew)
                {
                    PostMessage((IntPtr)0xFFFF, WM_SHOW_HOLE, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                var app = new Application();
                app.Run(new MainWindow());
            }
        }
    }
}
