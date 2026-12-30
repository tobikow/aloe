using System;
using System.Windows;
using System.Windows.Interop;

namespace AirPlayServer;

// Asks about one AirDrop offer in the corner of the screen, then shows its
// progress. Closing the window declines the offer, or cancels the transfer.
public partial class AirDropRequestWindow : Window
{
    private const double ScreenMargin = 12;

    private enum Stage
    {
        Asking,
        Receiving,
        // Nothing is left to tell the sender.
        Settled,
    }

    private readonly Action<bool, bool> answer;
    private readonly Action cancel;
    private readonly int position;
    private Stage stage = Stage.Asking;

    // answer gets whether to accept, and whether to do so from now on.
    // position counts the windows that are already open.
    internal AirDropRequestWindow(AirDropOffer offer, Action<bool, bool> answer, Action cancel, int position)
    {
        this.answer = answer;
        this.cancel = cancel;
        this.position = position;
        InitializeComponent();
        bool link = offer.Files.Count == 0 && offer.Links.Count > 0;
        TitleText.Text = link ? $"{offer.Sender} wants to share a link" : $"{offer.Sender} wants to send you";
        SummaryText.Text = offer.Summary;
        SummaryText.ToolTip = offer.Files.Count > 0 ? string.Join("\n", offer.Files) : null;
        AcceptButton.Content = link ? "Open" : "Accept";
        // Without a checked Apple ID there is only a name, which anybody can use.
        AlwaysCheck.Visibility = offer.Account != null ? Visibility.Visible : Visibility.Collapsed;
        Win32.MessageBeep(Win32.MbIconAsterisk);
    }

    public bool Cancelled { get; private set; }

    internal void ShowProgress(long done, long? total)
    {
        Progress.IsIndeterminate = total is null or 0;
        Progress.Value = total is > 0 ? (double)done / total.Value : 0;
    }

    // The offer has ended without this window.
    internal void CloseRetired()
    {
        if (stage != Stage.Settled)
        {
            stage = Stage.Settled;
            Close();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.RemoveMinimizeAndMaximize(new WindowInteropHelper(this).Handle);
    }

    // Above the notification area, and above the windows that are already there.
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Rect area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - ScreenMargin;
        Top = Math.Max(area.Top, area.Bottom - (ActualHeight + ScreenMargin) * (position + 1));
    }

    protected override void OnClosed(EventArgs e)
    {
        Stage closedIn = stage;
        stage = Stage.Settled;
        Cancelled = closedIn != Stage.Settled;
        if (closedIn == Stage.Asking)
        {
            answer(false, false);
        }
        else if (closedIn == Stage.Receiving)
        {
            cancel();
        }
        base.OnClosed(e);
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (stage != Stage.Asking)
        {
            return;
        }
        stage = Stage.Receiving;
        AskPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        answer(true, AlwaysCheck.IsChecked == true);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
