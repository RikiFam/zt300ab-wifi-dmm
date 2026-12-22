using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using BluetoothDLL.Bluetooth.Events;

namespace BluetoothDMM
{
    public partial class App
    {
        private EventWaitHandle showMeter;
        private RegisteredWaitHandle showRegistration;

        private bool StartSingleInstance()
        {
            bool first;
            showMeter = new EventWaitHandle(false, EventResetMode.AutoReset,
                @"Local\BluetoothDMM.ZT300AB.Show", out first);
            if (!first)
            {
                showMeter.Set();
                showMeter.Dispose();
                return false;
            }
            // A second launch during the splash screen is delivered after startup.
            showRegistration = ThreadPool.RegisterWaitForSingleObject(showMeter, (state, timedOut) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (MainWindow is BluetoothDMM.MainWindow meter) meter.RestoreMeter();
                }));
            }, null, Timeout.Infinite, false);
            Exit += (sender, args) =>
            {
                showRegistration.Unregister(null);
                showMeter.Dispose();
            };
            return true;
        }
    }

    internal static class XperiaPacket
    {
        private static readonly object decoder = new object();

        public static DataChangedEventArgs Decode(byte[] frame, long at)
        {
            if (frame.Length != 11) throw new InvalidDataException("Ожидался пакет ZT-300AB");
            lock (decoder)
            {
                var values = BluetoothDLL.Bluetooth.Utilities.ParseGattValue(frame, false, 0);
                if (values.Count < 17 || (string)values[0] == "Error") throw new InvalidDataException("Ошибка пакета ZT-300AB");
                return new DataChangedEventArgs
                {
                    ReceivedUtc = DateTimeOffset.FromUnixTimeMilliseconds(at),
                    MyGattCData = ((string)values[0]).Trim(),
                    MyGattCDataSymbol = (string)values[1],
                    MyGattCDataMax = (bool)values[2],
                    MyGattCDataMin = (bool)values[3],
                    MyGattCDataTrue_RMS = (bool)values[4],
                    MyGattCDataAutoRange = (bool)values[5],
                    MyGattCDataDiode = (bool)values[6],
                    MyGattCDataContinuity = (bool)values[7],
                    MyGattCDataHold = (bool)values[8],
                    MyGattCDataACDC = (string)values[11],
                    MyGattCDataBattery = (bool?)values[12],
                    MyGattCDataRel = (bool)values[14]
                };
            }
        }

        public static Measurement Reading(DataChangedEventArgs arg)
        {
            var flags = new System.Collections.Generic.List<string>();
            if (arg.MyGattCDataHold) flags.Add("УДЕРЖ.");
            if (arg.MyGattCDataRel) flags.Add("ОТН.");
            if (arg.MyGattCDataMin) flags.Add("МИН.");
            if (arg.MyGattCDataMax) flags.Add("МАКС.");
            if (arg.MyGattCDataTrue_RMS) flags.Add("СКЗ");
            if (arg.MyGattCDataBattery == true) flags.Add("БАТАРЕЯ");
            return Measurement.Create(arg.MyGattCData, arg.MyGattCDataSymbol, null, arg.MyGattCDataACDC,
                arg.MyGattCDataAutoRange, arg.MyGattCDataDiode, arg.MyGattCDataContinuity, string.Join(", ", flags), null);
        }
    }

    internal sealed class XperiaEvent
    {
        public long id { get; set; }
        public string session { get; set; }
        public long at { get; set; }
        public long elapsed { get; set; }
        public string raw { get; set; }

        public MeasurementEvent ToRow(string source) => new MeasurementEvent
        {
            Schema = 1, Source = source, Sequence = id,
            Session = "xperia-" + Guid.Parse(session).ToString("N"),
            Utc = DateTimeOffset.FromUnixTimeMilliseconds(at).UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
            ElapsedMs = elapsed, Device = "ZT-300AB", DeviceId = MainWindow.MeterAddress,
            Kind = string.IsNullOrEmpty(raw) ? MeasurementHistory.Disconnected : MeasurementHistory.Sample,
            Reading = string.IsNullOrEmpty(raw) ? null : XperiaPacket.Reading(XperiaPacket.Decode(Convert.FromBase64String(raw),at))
        };
    }

    internal sealed class XperiaFeed
    {
        public string journal { get; set; }
        public XperiaEvent latest { get; set; }
        public XperiaEvent[] events { get; set; }
    }

    public partial class MainWindow
    {
        internal void RestoreMeter()
        {
            if (historyStopping) return;
            if (!IsVisible || WindowState == WindowState.Minimized) Show_Click(null, null);
            Activate();
        }

        internal const string MeterAddress = "ZT-300AB";
        private readonly WifiSettings wifiSettings = WifiSettings.Load();
        private volatile bool useXperia;
        private volatile int wifiGeneration;
        private TcpClient liveSocket;
        private readonly HttpClient xperiaHttp = new HttpClient(new HttpClientHandler
        {
            UseProxy = false, AllowAutoRedirect = false
        }) { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 512000 };

        private void ClearXperia(string status)
        {
            measurementHistory.XperiaLive(null);
            GotFirstData = false;
            mqttReading = null;
            Is_Connected.IsChecked = false;
            Connected = 0;
            TxtStatus.IsEnabled = true;
            textDevicename.Text = "";
            textStatus.Text = status;
            MyGattCData.Text = "----";
            MyGattCDataSymbol.Text = MyGattCDataACDC.Text = MyGattCDataSDisplay.Text = "";
            MyGattCDataBluetooth.Visibility = Visibility.Collapsed;
            MyGattCDataDiode.Visibility = MyGattCDataContinuity.Visibility = Visibility.Collapsed;
            True_RMS.Visibility = MyGattCDataMax.Visibility = MyGattCDataMin.Visibility = Visibility.Collapsed;
            MyGattCDataRel.Visibility = Visibility.Collapsed;
            Meter.Value = 0;
            SetMeasurementDisplay(null);
        }

        private async Task InitializeMeterSource()
        {
            if (WifiSettings.ValidAddress(wifiSettings.Address)) await UseWifi(false);
            else ClearXperia("Выберите Bluetooth или Wi-Fi в меню");
            _ = PollXperia();
        }

        private async Task UseWifi(bool edit = true)
        {
            if (edit && !wifiSettings.Edit(this)) return;
            wifiGeneration++;
            liveSocket?.Close();
            measurementHistory.HubSource = MeasurementHistory.XperiaSource + " · " + wifiSettings.Address;
            useXperia = true;
            _dataMonitor.AutoReconnect = false;
            if (_dataMonitor.IsConnected)
            {
                measurementHistory.Connection(false, SelectedDeviceName, SelectedDeviceId);
                await _dataMonitor.DisconnectAsync();
            }
            SelectedDeviceName = "ZT-300AB · Wi-Fi";
            SelectedDeviceId = MeterAddress;
            ClearXperia("Wi-Fi · подключение к телефону");
        }

        private string Hub => "http://" + wifiSettings.Address + ":8798";

        private async Task SyncXperia()
        {
            var json = new JavaScriptSerializer();
            while (!historyStopping)
            {
                try
                {
                    if (!useXperia) { await Task.Delay(500); continue; }
                    var generation = wifiGeneration;
                    var cursor = await Task.Run(() => measurementHistory.XperiaCursor);
                    var response = await xperiaHttp.GetStringAsync(Hub + "/feed?after=" + cursor).ConfigureAwait(false);
                    if (!useXperia || generation != wifiGeneration) continue;
                    var feed = json.Deserialize<XperiaFeed>(response);
                    var expectedSource = MeasurementHistory.XperiaSource + " · " + wifiSettings.Address +
                        (Guid.TryParse(feed.journal, out var identity) ? " · " + identity.ToString("N") : "");
                    if (measurementHistory.HubSource != expectedSource)
                    { measurementHistory.HubSource = expectedSource; continue; }
                    var items = feed.events;
                    foreach (var item in items)
                    {
                        if (historyStopping || !useXperia || generation != wifiGeneration) break;
                        measurementHistory.ImportXperia(item.ToRow(measurementHistory.HubSource));
                    }
                    if (items.Length == 250) continue;
                    if (useXperia && streamOnline && feed.latest?.raw != null)
                        measurementHistory.XperiaLive(feed.latest.ToRow(measurementHistory.HubSource));
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                await Task.Delay(950).ConfigureAwait(false);
            }
        }

        private volatile bool streamOnline;

        private void ShowXperia(byte[] packet, long at)
        {
            if (historyStopping || !useXperia) return;
            streamOnline = at != 0;
            if (!streamOnline)
            {
                ClearXperia("Wi-Fi · мультиметр отключён");
                return;
            }
            var arg = XperiaPacket.Decode(packet, at);
            if (!GotFirstData)
            {
                TxtStatus.IsEnabled = true;
                textDevicename.Text = "ZT-300AB · ";
                textStatus.Text = "Wi-Fi";
                Is_Connected.IsChecked = true;
                Connected = 1;
                dispatcherTimer.Start();
            }
            DMM_DataParserOnValueChanged(this, arg);
        }

        private async Task PollXperia()
        {
            _ = SyncXperia();
            while (!historyStopping)
            {
                if (!useXperia)
                {
                    await Task.Delay(300);
                    continue;
                }
                try
                {
                    using (var socket = new TcpClient())
                    {
                        var generation = wifiGeneration;
                        liveSocket = socket;
                        var connect = socket.ConnectAsync(wifiSettings.Address, 8799);
                        if (await Task.WhenAny(connect, Task.Delay(2500)) != connect) throw new TimeoutException();
                        await connect;
                        socket.ReceiveTimeout = 3500;
                        await Task.Run(() =>
                        {
                            using (var reader = new BinaryReader(socket.GetStream()))
                            {
                                while (useXperia && !historyStopping && generation == wifiGeneration)
                                {
                                    var at = IPAddress.NetworkToHostOrder(reader.ReadInt64());
                                    var packet = reader.ReadBytes(11);
                                    if (packet.Length != 11) throw new EndOfStreamException();
                                    if (socket.Available >= 19) continue;
                                    Dispatcher.Invoke(() => { if (generation == wifiGeneration) ShowXperia(packet, at); });
                                }
                            }
                        });
                    }
                }
                catch (Exception ex)
                {
                    if (historyStopping || !useXperia) continue;
                    Debug.WriteLine(ex);
                    streamOnline = false;
                    ClearXperia("Wi-Fi · нет связи с Xperia");
                    await Task.Delay(500);
                }
            }
        }
    }
}
