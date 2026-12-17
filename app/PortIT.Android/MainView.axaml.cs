using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace PortIT.Mobile;

public partial class MainView : UserControl
{
    private CancellationTokenSource? _cts;
    private readonly StringBuilder _log = new();

    public MainView()
    {
        InitializeComponent();
        RunButton.Click += OnRunClick;
        CancelButton.Click += (_, _) => _cts?.Cancel();
    }

    private void AppendLog(string line)
    {
        _log.AppendLine(line);
        Dispatcher.UIThread.Post(() => LogText.Text = _log.ToString());
    }

    private async void OnRunClick(object? sender, RoutedEventArgs e)
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _log.Clear();
        LogText.Text = "Running PortIT.Engine.Worker...";
        RunButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        BusyBar.IsVisible = true;

        try
        {
            var rawJson = RequestBox.Text?.Trim() ?? "{}";
            var node = JsonNode.Parse(rawJson)?.AsObject()
                       ?? throw new InvalidOperationException("Invalid JSON object.");

            if (!node.ContainsKey("game") && !string.IsNullOrWhiteSpace(GameBox.Text))
                node["game"] = GameBox.Text.Trim();
            if (!node.ContainsKey("source") && !string.IsNullOrWhiteSpace(SourceBox.Text))
                node["source"] = SourceBox.Text.Trim();
            if (!node.ContainsKey("out") && !string.IsNullOrWhiteSpace(OutBox.Text))
                node["out"] = OutBox.Text.Trim();

            var token = _cts.Token;
            var result = await Task.Run(() =>
            {
                var worker = new PortIT.Engine.Worker(AppendLog, token);
                return worker.Run(node);
            }, CancellationToken.None);

            AppendLog("\n--- RESPONSE ---\n" + result.ToJsonString());
        }
        catch (Exception ex)
        {
            AppendLog("\nERROR: " + ex.Message);
        }
        finally
        {
            RunButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            BusyBar.IsVisible = false;
        }
    }
}
