using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EkranKalem.Annotation;
using EkranKalem.Streaming;
using Microsoft.AspNetCore.Connections;

namespace EkranKalem.ControlPanel;

public partial class MainWindow : Window
{
    private static readonly Brush MutedInk = new SolidColorBrush(Color.FromRgb(179, 189, 206));
    private static readonly Brush ErrorInk = new SolidColorBrush(Color.FromRgb(255, 180, 169));
    private readonly HostIdentity _identity = new();
    private DisplayServer? _display;
    private AnnotationSession? _annotation;
    private bool _transitioning;
    private bool _amyuniAvailable;
    private bool _amyuniActive;

    public MainWindow()
    {
        InitializeComponent();
        Adapters.ItemsSource = LocalAdapters().ToArray();
        Adapters.SelectedIndex = 0;
        AllowPen.IsChecked = _identity.AllowPen;
        var lastDisplay = _identity.ReadDisplayPreference();
        DisplayMode.SelectedIndex = lastDisplay.Extended ? 1 : 0;
        DisplayMode.SelectionChanged += (_, _) => LoadMonitors();
        MonitorChoice.SelectionChanged += (_, _) => RefreshControls();
        Adapters.SelectionChanged += (_, _) => RefreshControls();
        LoadMonitors(lastDisplay.Name);
        Loaded += (_, _) => Reveal(Body);
    }

    private void RefreshMonitorsClick(object sender, RoutedEventArgs e) => LoadMonitors();

    private void LoadMonitors(string? preferredDisplay = null)
    {
        var extended = DisplayMode.SelectedIndex == 1;
        var previous = preferredDisplay ?? (MonitorChoice.SelectedItem as WindowsMonitor)?.DeviceName;
        var connected = WindowsMonitor.Connected();
        _amyuniActive = connected.Any(monitor => monitor.IsAmyuni);
        _amyuniAvailable = extended && (_amyuniActive || AmyuniDisplay.IsInstalled);
        var displays = connected
            .Where(monitor => extended ? monitor.IsVirtual && !monitor.IsPrimary : !monitor.IsVirtual).ToArray();
        MonitorChoice.ItemsSource = displays;
        MonitorChoice.SelectedItem = displays.FirstOrDefault(monitor => monitor.DeviceName == previous)
            ?? displays.FirstOrDefault();
        RefreshControls();
        if (extended && displays.Length == 0 && _amyuniAvailable && !_amyuniActive)
            SetStatus("Tableti ayrı Windows ekranı yapmak için Sanal ekranı aç.");
        else if (extended && displays.Length == 0)
            SetStatus("Etkin sanal ekran yok. Sürücüyü kurduktan sonra Windows’ta Genişlet’i seç ve Yenile’ye bas.");
        else if (Adapters.SelectedItem is null)
            SetStatus("Ağ bağlantısı bulunamadı. Ethernet veya Wi-Fi bağlantını kontrol et.", true);
        else
            SetStatus(extended ? "Pencereleri Windows’taki sanal ekrana taşı." : "Mevcut Windows ekranlarından birini seç.");
    }

    private async void ToggleVirtualClick(object sender, RoutedEventArgs e)
    {
        if (_transitioning || _display is not null || !_amyuniAvailable)
            return;

        _transitioning = true;
        RefreshControls();
        var connect = !_amyuniActive;
        string? failure = null;
        SetStatus(connect ? "Windows sanal ekranı açıyor." : "Windows sanal ekranı kapatıyor.");
        try
        {
            var displays = WindowsMonitor.Connected().Where(monitor => monitor.IsAmyuni).ToArray();
            if (displays.Length > 1 || displays.Any(monitor => monitor.IsPrimary))
                throw new InvalidOperationException("Windows Ekran Ayarları’nda tek bir ayrı sanal ekran bırak.");

            if (connect == (displays.Length == 0))
                AmyuniDisplay.SetConnected(connect);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            while (true)
            {
                var screen = WindowsMonitor.Connected().FirstOrDefault(monitor => monitor.IsAmyuni);
                if (connect == (screen is not null))
                {
                    if (screen is not null && !WindowsDisplayModes.FitAmyuniTablet(screen))
                        failure = "Sanal ekran açıldı; Windows 2560 × 1600 sunmadığı için mevcut çözünürlük kullanılıyor.";
                    break;
                }

                await Task.Delay(150, timeout.Token);
            }
        }
        catch (OperationCanceledException)
        {
            failure = "Windows sanal ekranı hazırlayamadı. Ekran Ayarları’nda Genişlet’i seçip Yenile’ye bas.";
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            failure = $"Sanal ekran ayarlanamadı: {error.Message}";
        }
        finally
        {
            _transitioning = false;
            LoadMonitors();
            if (failure is not null)
                SetStatus(failure, true);
        }
    }

    private static IEnumerable<NetworkChoice> LocalAdapters() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(item => item.OperationalStatus == OperationalStatus.Up &&
            item.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
        .OrderBy(item => item.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1)
        .SelectMany(item => item.GetIPProperties().UnicastAddresses
            .Where(address => DisplayServer.IsLocal(address.Address) && !IPAddress.IsLoopback(address.Address))
            .Select(address => new NetworkChoice(item.Name, address.Address)));

    private async void StartStreamClick(object sender, RoutedEventArgs e)
    {
        if (_transitioning || _display is not null || Adapters.SelectedItem is not NetworkChoice adapter ||
            MonitorChoice.SelectedItem is not WindowsMonitor monitor)
            return;

        _transitioning = true;
        RefreshControls();
        SetStatus("Yayın açılıyor.");
        try
        {
            var allowPen = AllowPen.IsChecked == true;
            var allowTouch = AllowTouch.IsChecked == true;
            var allowAudio = AllowAudio.IsChecked == true;
            var allowUsb = AllowUsb.IsChecked == true;
            var extended = DisplayMode.SelectedIndex == 1;
            var framesPerSecond = FrameRate.SelectedIndex == 1 ? WindowsDisplayModes.HighFrameRate : 60;
            var quality = QualityChoice.SelectedIndex switch
            {
                1 => VideoQuality.Compact,
                2 => VideoQuality.Detail,
                _ => VideoQuality.Balanced,
            };
            var existingIdentity = _identity.HasIdentity;
            _display = await Task.Run(() =>
            {
                _identity.SetAllowPen(allowPen);
                var (certificate, token) = _identity.Open();
                return DisplayServer.StartAsync(adapter.Address, HostIdentity.Port, allowPen: allowPen,
                    monitor: monitor, framesPerSecond: framesPerSecond, savedCertificate: certificate,
                    savedToken: token, allowTouch: allowTouch, allowAudio: allowAudio, allowUsb: allowUsb,
                    setInkEraser: SetInkEraser, quality: quality);
            });
            PairingCode.Text = _display.PairingCode;
            try { _identity.RememberDisplay(extended, monitor.DeviceName); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { Trace.TraceWarning("EkranKalem could not remember the selected display: {0}", error.GetType().Name); }
            PairingDetails.IsExpanded = !existingIdentity;
            PairingPanel.Visibility = Visibility.Visible;
            SetStatus(existingIdentity ? "Yayın açık. Kayıtlı tablette Bağlan’a dokun."
                : "Yayın açık. Kodu yalnızca ilk eşleştirmede tablete gir.");
            if (allowUsb)
            {
                var command = $"adb reverse tcp:{HostIdentity.Port} tcp:{HostIdentity.Port}";
                SetStatus($"Yayın açık. USB için {command} çalıştırıp tablette USB ile bağlan’a dokun.");
            }
            Reveal(PairingPanel);
        }
        catch (CryptographicException)
        {
            SetStatus("Eşleşme anahtarı okunamadı. Tablet eşleşmesini kaldırıp tekrar eşleştir.", true);
        }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "framesPerSecond")
        {
            SetStatus("Seçili ekran şu an 120 Hz değil. Windows Görüntü Ayarları’nı kontrol et veya 60 fps seç.", true);
        }
        catch (IOException error) when (error.InnerException is AddressInUseException)
        {
            SetStatus($"Yayın portu ({HostIdentity.Port}) kullanımda. Başka bir EkranKalem açıksa kapatıp tekrar dene.", true);
        }
        catch (Exception error)
        {
            Trace.TraceError("EkranKalem could not start: {0}", error.GetType().Name);
            Console.Error.WriteLine(error);
            SetStatus("Yayın açılamadı. Ağ bağdaştırıcını ve başka bir yayının açık olup olmadığını kontrol et.", true);
        }
        finally
        {
            _transitioning = false;
            RefreshControls();
        }
    }

    private async void StopStreamClick(object sender, RoutedEventArgs e) => await StopDisplayAsync();

    private async Task StopDisplayAsync()
    {
        if (_display is not { } display || _transitioning)
            return;

        _transitioning = true;
        RefreshControls();
        try
        {
            await display.DisposeAsync();
            SetStatus("Yayın kapalı.");
        }
        catch (Exception error)
        {
            Trace.TraceError("EkranKalem could not stop: {0}", error.GetType().Name);
            SetStatus("Yayın kapanırken hata oldu. Gerekirse EkranKalem'i kapat.", true);
        }
        finally
        {
            _display = null;
            _transitioning = false;
            PairingPanel.Visibility = Visibility.Collapsed;
            PairingCode.Clear();
            RefreshControls();
        }
    }

    private void SetInkEraser(bool enabled)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.Invoke(() => _annotation?.SetRemotePenEraser(enabled));
    }

    private void OpenInkClick(object sender, RoutedEventArgs e)
    {
        if (_annotation is { IsOpen: true })
            return;

        _annotation = MonitorChoice.SelectedItem is WindowsMonitor selected
            ? new AnnotationSession(selected.Left + selected.Width / 2, selected.Top + selected.Height / 2)
            : new AnnotationSession();
        try { _annotation.Show(); }
        catch (InvalidOperationException) { SetStatus("Çizim araçları açılamadı. EkranKalem'i yeniden aç.", true); }
    }

    private void ResetPairingClick(object sender, RoutedEventArgs e)
    {
        if (_display is not null || _transitioning)
            return;
        if (MessageBox.Show(this, "Eski bağlantı kodu geçersiz olacak. Tablet bir kez yeniden eşleşecek.",
                "Tablet eşleşmesini kaldır", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        try
        {
            _identity.Reset();
            AllowPen.IsChecked = false;
            RefreshControls();
            SetStatus("Eşleşme kaldırıldı. Yayını açınca yeni kod gösterilecek.");
        }
        catch (IOException) { SetStatus("Eşleşme kaldırılamadı. EkranKalem’i yeniden açıp dene.", true); }
        catch (UnauthorizedAccessException) { SetStatus("Eşleşme dosyasına erişilemedi.", true); }
    }

    private void CopyCode(object sender, RoutedEventArgs e)
    {
        if (_display is null)
            return;

        try
        {
            Clipboard.SetText(_display.PairingCode);
            SetStatus("Kod kopyalandı. Tablette EkranKalem'e yapıştır.");
        }
        catch (ExternalException)
        {
            SetStatus("Pano şu an kullanılamıyor. Bağlantı kodunu seçip yeniden kopyala.", true);
        }
    }

    private async void CloseWindow(object? sender, CancelEventArgs e)
    {
        if (_transitioning || _display is not null)
        {
            e.Cancel = true;
            if (!_transitioning)
            {
                await StopDisplayAsync();
                _ = Dispatcher.BeginInvoke(Close);
            }
            return;
        }

        _annotation?.Dispose();
    }

    private void RefreshControls()
    {
        Adapters.IsEnabled = _display is null && !_transitioning;
        AllowPen.IsEnabled = Adapters.IsEnabled;
        AllowTouch.IsEnabled = Adapters.IsEnabled;
        AllowAudio.IsEnabled = Adapters.IsEnabled;
        AllowUsb.IsEnabled = Adapters.IsEnabled;
        QualityChoice.IsEnabled = Adapters.IsEnabled;
        DisplayMode.IsEnabled = Adapters.IsEnabled;
        MonitorChoice.IsEnabled = Adapters.IsEnabled;
        RefreshMonitors.IsEnabled = Adapters.IsEnabled;
        ToggleVirtual.Visibility = DisplayMode.SelectedIndex == 1 && _amyuniAvailable
            ? Visibility.Visible : Visibility.Collapsed;
        ToggleVirtual.Content = _amyuniActive ? "Sanal ekranı kapat" : "Sanal ekranı aç";
        ToggleVirtual.IsEnabled = Adapters.IsEnabled;
        var selected = MonitorChoice.SelectedItem as WindowsMonitor;
        var hertz = selected is null ? 0 : WindowsDisplayModes.CurrentHertz(selected);
        Rate120.IsEnabled = hertz >= WindowsDisplayModes.HighFrameRate;
        if (!Rate120.IsEnabled)
            FrameRate.SelectedIndex = 0;
        FrameRate.IsEnabled = Adapters.IsEnabled && selected is not null;
        RateHint.Text = hertz switch
        {
            >= WindowsDisplayModes.HighFrameRate => $"Windows çıkışı: {hertz} Hz. 120 fps bir yayın hedefidir.",
            > 0 => $"Windows çıkışı: {hertz} Hz. 120 fps için Windows’ta 120 Hz veya üstünü seç.",
            _ => selected is null ? string.Empty : "Windows ekran hızı okunamadı. Yalnızca 60 fps kullanılabilir.",
        };
        StartStream.IsEnabled = Adapters.IsEnabled && Adapters.SelectedItem is not null && MonitorChoice.SelectedItem is not null;
        StopStream.IsEnabled = _display is not null && !_transitioning;
        ResetPairing.IsEnabled = Adapters.IsEnabled && _identity.HasIdentity;
    }

    private void SetStatus(string message, bool error = false)
    {
        StatusLine.Text = message;
        StatusLine.Foreground = error ? ErrorInk : MutedInk;
    }

    private static void Reveal(UIElement element)
    {
        if (!SystemParameters.ClientAreaAnimation || element.RenderTransform is not TranslateTransform translation)
            return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(220);
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        translation.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = ease });
    }

    private sealed record NetworkChoice(string Name, IPAddress Address)
    {
        public string Label => $"{Name} ({Address})";
    }
}
