using System.Windows;
using System.Windows.Media;
using SnipRec.Native;

namespace SnipRec.UI;

public partial class RecordingBorderWindow : Window
{
    internal RecordingBorderWindow(PhysicalRect rect, bool scrolling = false)
    {
        InitializeComponent();
        if (scrolling)
        {
            Frame.Triggers.Clear();
            Frame.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0xD3, 0xEE));
        }
        void Place()
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Frame.BorderThickness = new Thickness(2 / dpi.DpiScaleX, 2 / dpi.DpiScaleY,
                2 / dpi.DpiScaleX, 2 / dpi.DpiScaleY);
            RecordingWindowPlacement.Place(this, rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4);
        }
        SourceInitialized += (_, _) =>
        {
            RecordingWindowPlacement.Configure(this, Win32Api.WsExTransparent | Win32Api.WsExLayered);
            Place();
        };
        Loaded += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => { if (IsVisible) Place(); });
    }
}
