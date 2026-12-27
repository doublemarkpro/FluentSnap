// The visual shell follows FluentFind. Inno owns all detection and installation.
using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

internal sealed partial class Wizard
{
    static T Load<T>(string name)
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            return (T)XamlReader.Load(stream);
    }

    readonly Window window = Load<Window>("Wizard.xaml");
    readonly SetupEngine engine;
    readonly bool repair;
    readonly TextBox location;
    readonly Button primary, secondary;
    readonly CheckBox shortcut, startup;
    readonly ProgressBar meter;
    int exitCode = 2, revision, missing;
    bool dark, closed, working, canCancel, cancelling;
    string directory;
    FolderPicker folders;
    Action primaryAction, secondaryAction;

    T Ui<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
    void Text(string name, string value) { Ui<TextBlock>(name).Text = value; }

    internal int Show()
    {
        window.ShowDialog();
        return exitCode;
    }

    const string UninstallKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\FluentSnap_is1";
    const string RunKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run";

    internal Wizard(SetupEngine engine) : this(engine, Registry.GetValue(UninstallKey, "InstallLocation", null) as string) { }

    Wizard(SetupEngine engine, string installed)
    {
        this.engine = engine;
        repair = !string.IsNullOrWhiteSpace(installed);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        directory = repair ? installed.TrimEnd('\\') : Path.Combine(local, @"Programs\FluentSnap");
        location = Ui<TextBox>("Location");
        primary = Ui<Button>("Primary");
        secondary = Ui<Button>("Secondary");
        shortcut = Ui<CheckBox>("Shortcut");
        startup = Ui<CheckBox>("Startup");
        meter = Ui<ProgressBar>("Meter");
        window.Title = (repair ? "更新或修复" : "安装") + " FluentSnap";
        Text("Version", "v" + Product.Version);
        Text("Space", "所需空间  " + Size(Product.InstalledBytes));
        Ui<ContentControl>("Art").Content = Load<Canvas>("Artwork.xaml");
        location.Text = directory.StartsWith(local + "\\", StringComparison.OrdinalIgnoreCase) ?
            "%LOCALAPPDATA%" + directory.Substring(local.Length) : directory;
        location.IsReadOnly = repair;
        if (repair)
        {
            Text("LocationTitle", "更新或修复现有安装");
            Ui<Button>("Browse").Visibility = Visibility.Collapsed;
            if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FluentSnap.lnk")))
                Keep(shortcut, "保留已有桌面快捷方式");
        }
        location.ToolTip = directory;
        location.TextChanged += delegate { Check(true); };
        Ui<Button>("Browse").Click += delegate { Browse(); };
        Ui<Button>("Theme").Click += delegate { Theme(!dark); };
        Ui<Button>("Minimize").Click += delegate { window.WindowState = WindowState.Minimized; };
        Ui<Button>("Dismiss").Click += delegate { window.Close(); };
        Ui<Grid>("Banner").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
            if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };
        Ui<TextBlock>("FolderTitle").MouseLeftButtonDown += delegate { window.DragMove(); };
        primary.Click += delegate { if (primaryAction != null) primaryAction(); };
        secondary.Click += delegate { if (secondaryAction != null) secondaryAction(); };
        window.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (secondaryAction != null) secondaryAction();
            else window.Close();
        };
        window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            e.Cancel = working;
            if (canCancel) Cancel();
        };
        window.Closed += delegate { closed = true; };
        var area = SystemParameters.WorkArea;
        var frame = Ui<Viewbox>("Frame");
        frame.MaxWidth = Math.Max(300, area.Width - 24);
        frame.MaxHeight = Math.Max(240, area.Height - 24);
        window.SourceInitialized += delegate { SetTextScale(); };
        window.DpiChanged += delegate { SetTextScale(); };
        Theme(object.Equals(0, Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                                                "AppsUseLightTheme", 1)));
        window.Loaded += delegate { Home(); };
    }

    static void Keep(CheckBox box, string tip)
    {
        box.IsEnabled = false;
        box.IsChecked = true;
        box.ToolTip = tip;
    }

    void SetTextScale()
    {
        TextOptions.SetTextFormattingMode(window, VisualTreeHelper.GetDpi(window).PixelsPerDip >= 1.5
            ? TextFormattingMode.Ideal : TextFormattingMode.Display);
    }

    void Browse()
    {
        ++revision;
        if (folders == null)
            folders = new FolderPicker(window, path => {
                if (path != null)
                {
                    location.Text = path;
                    location.CaretIndex = path.Length;
                    location.ScrollToEnd();
                }
                Home();
            }, (text, ready) => {
                Status(text, "Muted");
                primary.IsEnabled = ready;
            });
        Page("Picker");
        Actions("选择此位置", () => folders.Finish(true), "取消", () => folders.Finish(false));
        folders.Show(directory);
    }

    void Theme(bool night)
    {
        dark = night;
        Brush("Surface", "#FFFFFF", "#152033");
        Brush("Ink", "#122142", "#F2F7FF");
        Brush("Muted", "#52627B", "#B7C6DD");
        Brush("Line", "#DBE3EE", "#36485F");
        Brush("Field", "#F8FAFD", "#111C2E");
        Brush("Neutral", "#FFFFFF", "#25354B");
        Brush("Foot", "#F7F9FC", "#111B2C");
        Brush("Accent", "#1765E6", "#246CEA");
        Brush("Link", "#1464DA", "#88C4FF");
        Brush("Good", "#098261", "#54DAB1");
        Brush("Warn", "#BC4923", "#FFBA8C");
        window.Resources["SkyBase"] = ColorFrom("#D1EBFF", "#152A47");
        window.Resources["SkyGlow"] = ColorFrom("#ECF7FF", "#1E3454");
        window.Resources["SkyBlue"] = ColorFrom("#BFEBFF", "#115483");
        window.Resources["SkyViolet"] = ColorFrom("#D5D7FF", "#363675");
        Ui<Grid>("Sky").Opacity = night ? .58 : 1;
        var switcher = Ui<Button>("Theme");
        switcher.Content = night ? "\uE706" : "\uE708";
        switcher.ToolTip = night ? "切换到浅色" : "切换到深色";
        AutomationProperties.SetName(switcher, (string)switcher.ToolTip);
    }

    Color ColorFrom(string light, string night)
    {
        return (Color)ColorConverter.ConvertFromString(dark ? night : light);
    }

    void Brush(string key, string light, string night)
    {
        window.Resources[key] = new SolidColorBrush(ColorFrom(light, night));
    }

    static string Size(long bytes) { return (bytes / 1048576.0).ToString("F1") + " MiB"; }

    void Status(string text, string tone)
    {
        Text("Status", text);
        Ui<TextBlock>("Status").ToolTip = tone == "Warn" ? text : null;
        var icon = Ui<TextBlock>("StatusIcon");
        icon.SetResourceReference(TextBlock.ForegroundProperty, tone);
        icon.Text = tone == "Good" ? "\uE930" : tone == "Warn" ? "\uE7BA" :
                    tone == "Link" ? "\uE896" : "\uE946";
        icon.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void Page(string name)
    {
        foreach (var item in new[] { "Options", "Consent", "Progress", "Message" })
        {
            var panel = Ui<StackPanel>(item);
            panel.Visibility = item == name ? Visibility.Visible : Visibility.Collapsed;
            if (item == name && window.IsVisible && SystemParameters.ClientAreaAnimation)
                panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.45, 1, TimeSpan.FromMilliseconds(150)));
        }
    }

    void Actions(string label, Action action, string other = null, Action alternative = null, string glyph = null)
    {
        primaryAction = action;
        secondaryAction = alternative;
        primary.Visibility = label == null ? Visibility.Collapsed : Visibility.Visible;
        primary.IsEnabled = action != null;
        AutomationProperties.SetName(primary, label ?? "");
        Text("PrimaryText", label);
        Text("ActionIcon", glyph);
        Ui<TextBlock>("ActionIcon").Visibility = glyph == null ? Visibility.Collapsed : Visibility.Visible;
        secondary.Visibility = other == null ? Visibility.Collapsed : Visibility.Visible;
        secondary.Margin = new Thickness(0, 0, label == null ? 0 : 10, 0);
        secondary.Content = other;
        secondary.IsEnabled = alternative != null;
    }

    void Home()
    {
        Page("Options");
        Check(false);
    }

    internal static string ResolveDirectory(string input)
    {
        string path = Environment.ExpandEnvironmentVariables(input.Trim());
        if (path.Length < 3 || path[1] != ':' || !char.IsLetter(path[0]) || path[2] != '\\' ||
            path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(new[] { '/', '*', '?', ':' }, 2) >= 0)
            throw new InvalidOperationException("请输入完整的本地安装路径。");
        if (path.Split('\\').Any(s => s.EndsWith(".") || s.EndsWith(" ")))
            throw new InvalidOperationException("文件夹名不能以句点或空格结尾。");
        path = Path.GetFullPath(path).TrimEnd('\\');
        if (path.Length <= 2) throw new InvalidOperationException("请选择文件夹，不能直接安装到磁盘根目录。");
        if (path.Length > 160) throw new InvalidOperationException("安装路径过长，请选择不超过 160 个字符的路径。");
        if (File.Exists(path)) throw new InvalidOperationException("同名文件已存在，请选择其他文件夹。");
        return path;
    }

    // Estimated sizes for the SHA-256 pinned installers in tools/Runtimes.iss.
    sealed class Package
    {
        internal int Bit;
        internal string FileName, Name;
        internal long Bytes;
    }

    static readonly Package[] Packages = {
        new Package { Bit = 1, FileName = "VC_redist.x64.exe", Name = "Microsoft Visual C++ 运行库 (x64)", Bytes = 18863152 },
        new Package { Bit = 2, FileName = "windowsdesktop-runtime-x64.exe", Name = ".NET 10 桌面运行时 (x64)", Bytes = 60025416 },
        new Package { Bit = 4, FileName = "WindowsAppRuntimeInstall-x64.exe", Name = "Windows App Runtime 2 (x64)", Bytes = 125485368 }
    };

    // Ignore a stale result when the user edits the path or opens the picker.
    async void Check(bool typing)
    {
        int id = ++revision;
        string label = repair ? "更新或修复" : "立即安装";
        Status("正在检查安装环境…", "Muted");
        Actions(label, null, null, null, "\uE72A");
        if (typing) await Task.Delay(400);
        if (id != revision || closed) return;
        try
        {
            string path = ResolveDirectory(location.Text);
            directory = path;
            location.ToolTip = path;
            string run = Registry.GetValue(RunKey, "FluentSnap", null) as string;
            if (string.Equals(run, "\"" + Path.Combine(path, "FluentSnap.exe") + "\" --startup", StringComparison.OrdinalIgnoreCase))
                Keep(startup, "已启用，可在 FluentSnap 设置中关闭");
            else if (!startup.IsEnabled)
            {
                startup.IsEnabled = true;
                startup.IsChecked = false;
                startup.ToolTip = "登录 Windows 后静默启动，直接使用截图快捷键";
            }
            int mask = await Task.Run(() => {
                var drive = new DriveInfo(Path.GetPathRoot(path));
                if (!drive.IsReady || drive.AvailableFreeSpace < Product.InstalledBytes)
                    throw new IOException("磁盘不可用或剩余空间不足，请更改安装位置。");
                return engine.Probe(path);
            });
            if (id != revision || closed) return;
            Ready(mask);
        }
        catch (Exception e)
        {
            if (id != revision || closed) return;
            Status(e is ArgumentException || e is NotSupportedException ? "安装路径无效，请检查后重试。" : e.Message, "Warn");
            Actions("重新检查", Home, null, null, "\uE72C");
        }
    }

    void Ready(int mask)
    {
        missing = mask;
        if (missing == 0)
        {
            Status("运行环境已就绪", "Good");
            Actions(repair ? "更新或修复" : "立即安装", Apply, null, null, "\uE72A");
        }
        else
        {
            var list = Packages.Where(p => (missing & p.Bit) != 0);
            Status("需补装 " + list.Count() + " 项运行库，约 " + Size(list.Sum(p => p.Bytes)), "Link");
            Actions("查看组件", Consent, null, null, "\uE72A");
        }
    }

    void Consent()
    {
        Page("Consent");
        var list = Packages.Where(p => (missing & p.Bit) != 0).ToArray();
        Text("ConsentTitle", "下载并安装 " + list.Length + " 项运行库？");
        Ui<ItemsControl>("Packages").ItemsSource = list.Select(p => new { Name = p.Name, Size = Size(p.Bytes) }).ToArray();
        Status("从微软下载约 " + Size(list.Sum(p => p.Bytes)), "Link");
        Actions("下载并安装", Apply, "返回", Home, "\uE896");
    }

    void Work(string title, string detail, string status, bool allowCancel)
    {
        if (working && Ui<TextBlock>("TaskTitle").Text == title && Ui<TextBlock>("TaskDetail").Text == detail) return;
        working = true;
        canCancel = allowCancel;
        Ui<Button>("Dismiss").IsEnabled = canCancel;
        Text("TaskTitle", title);
        Text("TaskDetail", detail);
        Text("Count", "");
        meter.IsIndeterminate = true;
        Status(status, "Muted");
        Actions(null, null, canCancel ? "取消下载" : null, canCancel ? (Action)Cancel : null);
        if (Ui<StackPanel>("Progress").Visibility != Visibility.Visible) Page("Progress");
    }

    void Cancel()
    {
        if (!canCancel || cancelling) return;
        try { engine.CancelDownload(); }
        catch (IOException) { Status("暂时无法取消，请重试。", "Warn"); return; }
        catch (UnauthorizedAccessException) { Status("无法写入取消请求，请检查临时目录权限。", "Warn"); return; }
        cancelling = true;
        Text("TaskTitle", "正在取消下载…");
        Actions(null, null, "正在取消", null);
    }

    void Report(string frame)
    {
        string[] fields = frame.Split('|');
        long current, total;
        int percent;
        if (fields[0] == "download" && fields.Length == 4 && !cancelling &&
            long.TryParse(fields[2], out current) && long.TryParse(fields[3], out total))
        {
            var package = Packages.FirstOrDefault(p => p.FileName == fields[1]);
            if (package == null) return;
            Work("正在下载运行库", package.Name, "下载完成后将校验文件", true);
            if (total > 0)
            {
                meter.IsIndeterminate = false;
                meter.Value = 100.0 * current / total;
                Text("Count", Size(current) + " / " + Size(total) + "     " + (int)meter.Value + "%");
            }
        }
        else if (fields[0] == "runtime" && fields.Length == 2)
            Work("正在安装运行库", fields[1], "请留意 Windows 授权提示", false);
        else if (fields[0] == "copy" && fields.Length == 2 && int.TryParse(fields[1], out percent))
        {
            Work("正在安装 FluentSnap", "正在写入程序文件和快捷方式…", "请稍候", false);
            meter.IsIndeterminate = false;
            meter.Value = percent;
            Text("Count", percent + "%");
        }
    }

    async void Apply()
    {
        int id = ++revision;
        try
        {
            bool desktop = shortcut.IsChecked == true;
            bool auto = startup.IsChecked == true && startup.IsEnabled;
            Work("正在准备安装", "正在确认安装位置和运行环境…", "请稍候", false);
            var progress = new Progress<string>(frame => {
                if (working && id == revision) Report(frame);
            });
            await Task.Run(() => engine.Install(directory, missing, desktop, auto, progress));
            Finish();
        }
        catch (OperationCanceledException) { Home(); }
        catch (Exception e) { Fail(e.Message); }
        finally
        {
            working = canCancel = cancelling = false;
            Ui<Button>("Dismiss").IsEnabled = true;
            meter.IsIndeterminate = false;
        }
    }

    void Finish()
    {
        exitCode = 0;
        Page("Message");
        Text("MessageTitle", "安装完成");
        Text("MessageText", "现在可以打开 FluentSnap，也可以稍后从开始菜单启动。");
        Status("FluentSnap 已就绪", "Good");
        Actions("打开 FluentSnap", Launch, "完成", window.Close, "\uE72A");
    }

    void Launch()
    {
        try
        {
            using (Process.Start(new ProcessStartInfo(Path.Combine(directory, "FluentSnap.exe")) {
                UseShellExecute = false, WorkingDirectory = directory
            })) { }
        }
        catch (Exception)
        {
            Status("无法启动，请从开始菜单打开 FluentSnap。", "Warn");
            return;
        }
        window.Close();
    }

    void Fail(string reason)
    {
        exitCode = 1;
        Page("Message");
        Text("MessageTitle", "安装未完成");
        Text("MessageText", reason);
        Ui<TextBlock>("MessageText").ToolTip = reason;
        Status("可返回检查并重试", "Warn");
        Actions("返回", Home, "关闭", window.Close);
    }
}
