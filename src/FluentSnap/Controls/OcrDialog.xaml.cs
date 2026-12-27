using FluentSnap.Capture;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Bitmap = System.Drawing.Bitmap;

namespace FluentSnap.Controls;

public sealed partial class OcrDialog : ContentDialog
{
    private readonly Bitmap _image;
    private readonly CancellationTokenSource _stop = new();
    private readonly IReadOnlyList<string> _languages;
    private Task _reading = Task.CompletedTask;

    internal OcrDialog(Bitmap image, bool offerEditor)
    {
        InitializeComponent();
        _image = image;
        _languages = TextRecognizer.Languages.OrderByDescending(s => s.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (offerEditor) SecondaryButtonText = "编辑图片";
        foreach (var tag in _languages)
        {
            var name = new Windows.Globalization.Language(tag).NativeName;
            LanguagePicker.Items.Add(string.IsNullOrWhiteSpace(name) ? tag : name);
        }
        if (_languages.Count > 0) LanguagePicker.SelectedIndex = 0;
        if (_languages.Count < 2) LanguagePicker.Visibility = Visibility.Collapsed;
        if (_languages.Count == 1)
        {
            LanguageLabel.Text = LanguagePicker.SelectedItem.ToString();
            LanguageLabel.Visibility = Visibility.Visible;
        }
        LanguagePicker.SelectionChanged += (_, _) => Start();
        Opened += (_, _) => Start();
        Closing += (_, _) => _stop.Cancel();
    }

    internal async Task<ContentDialogResult> ReadAsync()
    {
        try
        {
            Output.Height = Math.Clamp(XamlRoot.Size.Height - 334, 136, 275);
            return await ShowAsync();
        }
        finally
        {
            // A closed dialog may still be finishing a Windows OCR call. The
            // capture owner can release the bitmap only after it has stopped.
            _stop.Cancel();
            await _reading;
            _stop.Dispose();
        }
    }

    private void Start()
    {
        if (!_stop.IsCancellationRequested && _reading.IsCompleted) _reading = RecognizeAsync();
    }

    private async Task RecognizeAsync()
    {
        IsPrimaryButtonEnabled = false;
        LanguagePicker.IsEnabled = false;
        Output.IsReadOnly = true;
        Output.Text = "";
        Output.PlaceholderText = "";
        Message.Text = "";
        Activity.Visibility = Visibility.Visible;
        Progress.IsActive = true;
        try
        {
            var index = LanguagePicker.SelectedIndex;
            var text = await TextRecognizer.RecognizeAsync(_image, index < 0 ? null : _languages[index], _stop.Token);
            if (_stop.IsCancellationRequested) return;
            Output.Text = text;
            Output.IsReadOnly = false;
            Output.Select(0, 0);
            if (string.IsNullOrWhiteSpace(text))
            {
                Output.PlaceholderText = "没有识别到文字";
                Message.Text = _languages.Count > 1 ? "试试框选更清晰的文字，或切换识别语言。" : "试试放大原文后重新框选。";
            }
            else RefreshCount();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_stop.IsCancellationRequested)
            {
                Message.Text = ex.Message;
                Output.PlaceholderText = "未能完成识别";
            }
        }
        finally
        {
            if (!_stop.IsCancellationRequested)
            {
                Activity.Visibility = Visibility.Collapsed;
                Progress.IsActive = false;
                LanguagePicker.IsEnabled = _languages.Count > 1;
            }
        }
    }

    private void TextEdited(object sender, TextChangedEventArgs args)
    {
        if (!Output.IsReadOnly) RefreshCount();
    }

    private void RefreshCount()
    {
        IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(Output.Text);
        if (IsPrimaryButtonEnabled) Output.PlaceholderText = "";
        if (Output.PlaceholderText.Length == 0)
            Message.Text = $"{Output.Text.Length} 个字符    ·    可编辑，选中文字后按 Ctrl + C 复制";
    }

    private void CopyText(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(Output.Text);
            if (!Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsRoamable = false }))
                throw new InvalidOperationException();
            Clipboard.Flush();
        }
        catch (Exception)
        {
            args.Cancel = true;
            Message.Text = "剪贴板暂不可用，请稍后重试或选中文字按 Ctrl + C。";
        }
    }
}
