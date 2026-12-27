using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

// Keep folder navigation in the same themed window. Enumerate directories off
// the UI thread, and discard stale results when switching drives or going back.
internal sealed class FolderPicker
{
    readonly Window window;
    readonly Action<string> select;
    readonly Action<string, bool> status;
    readonly ListBox items;
    readonly TextBlock current, empty;
    readonly Button up;
    CancellationTokenSource pending;
    string folder;

    internal FolderPicker(Window host, Action<string> choose, Action<string, bool> report)
    {
        window = host;
        select = choose;
        status = report;
        current = (TextBlock)host.FindName("FolderPath");
        empty = (TextBlock)host.FindName("FolderHint");
        items = (ListBox)host.FindName("Directories");
        up = (Button)host.FindName("Up");
        up.Click += delegate { Open(Path.GetDirectoryName(folder)); };
        items.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, args) => {
            var button = args.OriginalSource as Button;
            if (button != null) Open((string)button.Tag);
        }));
        var drives = (ItemsControl)host.FindName("Drives");
        drives.ItemsSource = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed ||
            d.DriveType == DriveType.Removable).Select(d => d.Name).ToArray();
        drives.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, args) => {
            var button = args.OriginalSource as Button;
            if (button != null) Open((string)button.Tag);
        }));
    }

    internal void Show(string initial)
    {
        ((Grid)window.FindName("Picker")).Visibility = Visibility.Visible;
        // Reopen the parent of the proposed FluentSnap subdirectory.
        Open(InitialParent(initial));
    }

    internal static string InitialParent(string initial)
    {
        string fallback = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(initial)) return fallback;
        if (Path.GetFileName(initial).Equals("FluentSnap", StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(initial) ?? fallback;
        return initial;
    }

    internal static string Destination(string path)
    {
        return Path.GetFileName(path).Equals("FluentSnap", StringComparison.OrdinalIgnoreCase)
            ? path : Path.Combine(path, "FluentSnap");
    }

    internal void Finish(bool accept)
    {
        if (pending != null) pending.Cancel();
        ((Grid)window.FindName("Picker")).Visibility = Visibility.Collapsed;
        select(accept ? Destination(folder) : null);
    }

    async void Open(string path)
    {
        if (path == null) return;
        if (pending != null) pending.Cancel();
        using (var request = new CancellationTokenSource())
        {
            pending = request;
            folder = path;
            current.Text = path;
            current.ToolTip = path;
            up.IsEnabled = Path.GetDirectoryName(path) != null;
            items.ItemsSource = null;
            empty.Text = "正在读取文件夹…";
            status("正在读取文件夹…", false);
            try
            {
                var children = await Task.Run(() =>
                    new DirectoryInfo(path).EnumerateDirectories().TakeWhile(d => !request.IsCancellationRequested)
                    .Where(d => (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                    .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(d => new { Name = d.Name, Folder = d.FullName }).ToArray());
                if (request.IsCancellationRequested) return;
                items.ItemsSource = children;
                if (children.Length > 0) items.ScrollIntoView(children[0]);
                empty.Text = children.Length == 0 ? "没有可浏览的子文件夹" : "";
                status(Destination(path) == path ? "使用当前 FluentSnap 文件夹" : "将在这里创建 FluentSnap 文件夹", true);
            }
            catch (Exception)
            {
                if (request.IsCancellationRequested) return;
                empty.Text = "无法读取此位置，请切换磁盘或返回上级目录。";
                status("当前位置不可用", false);
            }
            finally { if (pending == request) pending = null; }
        }
    }
}
