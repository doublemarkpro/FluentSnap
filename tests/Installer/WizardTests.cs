// Compiled into a separate .NET Framework test program. No Window.Show,
// application launch, runtime download, or product installation required.
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class WizardTests
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            using (var engine = new SetupEngine())
                Wizard.Verify(engine, args[0]);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}

internal sealed partial class Wizard
{
    static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Verify(SetupEngine engine, string output)
    {
        var view = new Wizard(engine, null);
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string expected = Path.Combine(root, @"Programs\FluentSnap");
        Assert(ResolveDirectory(view.location.Text) == expected, "default folder");
        Assert(FolderPicker.Destination(FolderPicker.InitialParent(expected)) == expected &&
            FolderPicker.Destination(expected) == expected, "picker does not duplicate app folder");
        Assert(!view.shortcut.IsChecked.Value && !view.startup.IsChecked.Value, "opt-in tasks");
        string[] invalid = { @"C:\", @"\\server\share", @"relative", @"C:\..\", @"C:\a*", "C:\\x\" /TASKS=startup" };
        foreach (var path in invalid)
        {
            try { ResolveDirectory(path); }
            catch (InvalidOperationException) { continue; }
            throw new Exception("Accepted " + path);
        }
        Assert(engine.Probe(Path.Combine(output, "安装 测试")) == 7, "read-only worker bridge and path quoting");
        view.Ready(0);
        view.Theme(false);
        view.Save(output, "setup-light");
        Assert(view.primary.IsEnabled && view.Ui<TextBlock>("PrimaryText").Text == "立即安装", "ready state");
        view.Theme(true);
        view.Save(output, "setup-dark");
        view.startup.IsChecked = true;
        view.Theme(false);
        Assert(view.startup.IsChecked.Value && !view.shortcut.IsChecked.Value, "theme retains options");
        for (int mask = 1; mask <= 7; ++mask)
        {
            view.Ready(mask);
            view.primaryAction();
            int count = (mask & 1) + ((mask >> 1) & 1) + (mask >> 2);
            Assert(view.Ui<ItemsControl>("Packages").Items.Count == count &&
                view.Ui<StackPanel>("Consent").Visibility == Visibility.Visible, "runtime list " + mask);
        }
        view.Theme(true);
        view.Save(output, "setup-runtimes");
        view.Report("download|windowsdesktop-runtime-x64.exe|30012708|60025416");
        Assert(view.canCancel && !view.meter.IsIndeterminate && view.meter.Value == 50, "download progress");
        view.Save(output, "setup-download");
        view.Cancel();
        Assert(view.cancelling && !view.secondary.IsEnabled, "cancellation pending");
        view.cancelling = false;
        view.Report("runtime|Microsoft Visual C++ 运行库 (x64)");
        Assert(!view.canCancel && view.meter.IsIndeterminate && !view.Ui<Button>("Dismiss").IsEnabled, "runtime is protected");
        view.Report("copy|64");
        Assert(!view.meter.IsIndeterminate && view.meter.Value == 64, "file progress");
        view.Theme(false);
        view.Save(output, "setup-copy");
        view.working = false;
        view.Ui<Button>("Dismiss").IsEnabled = true;
        view.Fail("请先保存截图和贴图，从托盘退出 FluentSnap。");
        Assert(view.secondary.IsEnabled && view.primary.IsEnabled && view.exitCode != 0, "retry state");
        view.Save(output, "setup-retry");
        view.Finish();
        Assert(view.exitCode == 0 && view.Ui<TextBlock>("PrimaryText").Text == "打开 FluentSnap", "launch action");
        view.Save(output, "setup-finished");
        var repair = new Wizard(engine, expected + "\\");
        Assert(repair.repair && repair.directory == expected && repair.location.IsReadOnly &&
            repair.Ui<Button>("Browse").Visibility == Visibility.Collapsed, "repair reuses install folder");
    }

    // A disconnected visual tree has no dispatcher layout pass between pages.
    static void Remeasure(DependencyObject element)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); ++i)
            Remeasure(VisualTreeHelper.GetChild(element, i));
        var control = element as UIElement;
        if (control != null) { control.InvalidateMeasure(); control.InvalidateArrange(); }
    }

    void Save(string folder, string name)
    {
        var frame = Ui<Viewbox>("Frame");
        var size = new Size(612, 448);
        frame.MaxWidth = size.Width;
        frame.MaxHeight = size.Height;
        TextOptions.SetTextFormattingMode(frame, TextFormattingMode.Ideal);
        Remeasure(frame);
        frame.Measure(size);
        frame.Arrange(new Rect(size));
        frame.UpdateLayout();
        var action = primary.Visibility == Visibility.Visible ? primary : secondary;
        if (action.Visibility == Visibility.Visible)
        {
            double edge = action.TransformToAncestor(frame).Transform(new Point(action.ActualWidth, 0)).X;
            Assert(Math.Abs(edge - 572) < 1, name + " button within footer (" + edge + ")");
        }
        var bitmap = new RenderTargetBitmap(1224, 896, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(folder, name + ".png"))) encoder.Save(file);
    }
}
