import argparse
import re
import shutil
from pathlib import Path


def replace_once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Expected exactly one occurrence: {old[:110]}")
    return text.replace(old, new, 1)


def edit(path, transform):
    before = path.read_text(encoding="utf-8-sig")
    after = transform(before)
    if after != before:
        path.write_text(after, encoding="utf-8-sig", newline="\r\n")


def patch_capture(wpf):
    event = wpf / "Bluetooth.Dmm/Events/DataChangedEventArgs.cs"
    edit(event, lambda text: replace_once(text, "        public string BeatsPerMinute",
        "        public DateTimeOffset ReceivedUtc { get; set; }\n"
        "        public long ReceivedTicks { get; set; }\n        public string BeatsPerMinute"))

    monitor = wpf / "Bluetooth.Dmm/GattMonitor.cs"
    def capture(text):
        text = replace_once(text, "                    _gattMeasurementCharacteristic.ValueChanged += GattValueChanged;",
            "                {\n                    olddata = new byte[] { 0 };\n"
            "                    _gattMeasurementCharacteristic.ValueChanged += GattValueChanged;\n                }")
        text = replace_once(text, "private async void GattValueChanged(GattCharacteristic sender, GattValueChangedEventArgs e)\n        {",
            "private async void GattValueChanged(GattCharacteristic sender, GattValueChangedEventArgs e)\n        {\n"
            "            var receivedUtc = DateTimeOffset.UtcNow;\n            var receivedTicks = Stopwatch.GetTimestamp();")
        return replace_once(text, "                    {\n\n                        MyGattCData = (string)GattData[0],",
            "                    {\n                        ReceivedUtc = receivedUtc,\n"
            "                        ReceivedTicks = receivedTicks,\n                        MyGattCData = (string)GattData[0],")
    edit(monitor, capture)


def patch_main(app):
    def patch_code(text):
        text = replace_once(text, "        private bool DevicePickerActive = false;",
            """        private bool DevicePickerActive = false;
        private readonly MeasurementHistory measurementHistory = new MeasurementHistory();
        private MeasurementHistoryWindow historyWindow;
        private volatile bool historyStopping;

        private void OpenMeasurementHistory()
        {
            if (historyWindow != null)
            {
                historyWindow.Activate();
                return;
            }
            historyWindow = new MeasurementHistoryWindow(measurementHistory) { Owner = this, Topmost = Topmost };
            historyWindow.Closed += (sender, args) => historyWindow = null;
            historyWindow.Show();
        }""")
        text = replace_once(text, "            base.OnClosing(e);\n",
            """            base.OnClosing(e);
            if (!e.Cancel)
            {
                historyStopping = true;
                measurementHistory.Connection(false, SelectedDeviceName, SelectedDeviceId);
            }
""")
        text = replace_once(text,
            "private async void DMM_DataParserOnValueChanged(object sender, DataChangedEventArgs arg)\n        {\n",
            """private async void DMM_DataParserOnValueChanged(object sender, DataChangedEventArgs arg)
        {
            if (!historyStopping)
            {
                var flags = new List<string>();
                if (arg.MyGattCDataHold) flags.Add("УДЕРЖ.");
                if (arg.MyGattCDataRel) flags.Add("ОТН.");
                if (arg.MyGattCDataMin) flags.Add("МИН.");
                if (arg.MyGattCDataMax) flags.Add("МАКС.");
                if (arg.MyGattCDataPeek) flags.Add("ПИК");
                if (arg.MyGattCDataInRush) flags.Add("ПУСК.");
                if (arg.MyGattCDataTrue_RMS) flags.Add("СКЗ");
                if (arg.MyGattCDataHV) flags.Add("ВЫС. НАПР.");
                if (arg.MyGattCDataBattery == true) flags.Add("БАТАРЕЯ");
                var reading = Measurement.Create(arg.MyGattCData, arg.MyGattCDataSymbol, arg.MyGattCDataFunc,
                    arg.MyGattCDataACDC, arg.MyGattCDataAutoRange, arg.MyGattCDataDiode,
                    arg.MyGattCDataContinuity, string.Join(", ", flags), arg.MyGattCDataSDisplay);
                measurementHistory.Observe(reading, arg.ReceivedUtc, arg.ReceivedTicks,
                    SelectedDeviceName, SelectedDeviceId);
            }
""")
        text = replace_once(text, '            d("Current connection status is: " + args.IsConnected);',
            '''            d("Current connection status is: " + args.IsConnected);
            if (!historyStopping)
                measurementHistory.Connection(args.IsConnected, SelectedDeviceName, SelectedDeviceId);''')
        text = replace_once(text, '                else if (SItem.Name == "Chart")',
            '''                else if (SItem.Name == "MeasurementHistoryItem")
                {
                    MyPopup.IsOpen = false;
                    Dispatcher.BeginInvoke(new Action(OpenMeasurementHistory));
                }
                else if (SItem.Name == "Chart")''')
        text = replace_once(text, "                    var result = devicePicker.ShowDialog();\n                    if (result.Value)",
            "                    var result = devicePicker.ShowDialog();\n                    if (result == true)")
        return text

    def patch_layout(text):
        start = text.index('<Popup StaysOpen="False" Width="230" Height="245" x:Name="MyPopup"')
        end = text.index('</Popup>', start) + len('</Popup>')
        original = text[start:end]
        menu = Path(__file__).with_name("Menu.xaml").read_text(encoding="utf-8").strip()
        # Preserve both original icon sets and the SVG preference, without the
        # individual negative margins used to position their old viewboxes.
        for name in ("ConnectTo", "ViewMenu", "Settings", "About"):
            item = original.split(f'<ListViewItem x:Name="{name}"', 1)[1].split('</ListViewItem>', 1)[0]
            image = re.search(r'<Image [^>]+>', item)[0]
            path = re.search(r'<Path [^>]+>', item)[0]
            source = re.search(r'Source="([^"]+)"', image)[1]
            geometry = re.search(r'Data="([^"]+)"', path)[1]
            png_visible, svg_visible = re.findall(r'Visibility="([^"]+)"', item)[:2]
            icons = (f'<Grid><Image Source="{source}" Stretch="Uniform" Visibility="{png_visible}"/>'
                     f'<Path Fill="Wheat" Stretch="Uniform" Data="{geometry}" Visibility="{svg_visible}"/></Grid>')
            menu = replace_once(menu, f'<!-- icon:{name} -->', icons)
        # The old toggle resized nav_pnl to 400px on every open. The new
        # popup sizes to its content and keeps the normal PopupAnimation fade.
        text = text[:start] + menu + text[end:]
        toggle = text.index('<Storyboard x:Name="HideStackPanel">')
        begin = text.rindex("<ToggleButton.Triggers>", 0, toggle)
        end = text.index("</ToggleButton.Triggers>", toggle) + len("</ToggleButton.Triggers>")
        if 'Storyboard.TargetName="nav_pnl"' not in text[begin:end]:
            raise ValueError("Unexpected upstream menu animation")
        return text[:begin] + text[end:]
    edit(app / "MainWindow.xaml.cs", lambda text: patch_wifi(patch_mode_display(patch_mqtt(patch_code(text)))))
    edit(app / "MainWindow.xaml", lambda text: patch_mode_layout(patch_layout(text)))


def patch_wifi(text):
    text = replace_once(text, "                await SearchDevices();",
        "                await InitializeMeterSource();")
    text = replace_once(text, "            if (Connected == 1)", "            if (Connected == 1 && SelectedDeviceId != null)")
    text = replace_once(text, "            Measurement displayReading = null;",
        "            if (useXperia != ReferenceEquals(sender, this)) return;\n            Measurement displayReading = null;")
    text = replace_once(text, "                measurementHistory.Observe(reading, arg.ReceivedUtc, arg.ReceivedTicks,\n                    SelectedDeviceName, SelectedDeviceId);",
        "                if (!useXperia) measurementHistory.Observe(reading, arg.ReceivedUtc, arg.ReceivedTicks,\n                    SelectedDeviceName, SelectedDeviceId);")
    text = replace_once(text, "                GotFirstData = true;",
        "                if (useXperia != ReferenceEquals(sender, this)) return;\n                GotFirstData = true;")
    text = replace_once(text, '            d("Current connection status is: " + args.IsConnected);',
        '            if (useXperia) return;\n            d("Current connection status is: " + args.IsConnected);')
    text = replace_once(text, "                historyStopping = true;",
        "                historyStopping = true;\n                xperiaHttp.Dispose();\n                measurementHistory.XperiaLive(null);")
    text = replace_once(text, '                if (SItem.Name == "ConnectTo")',
        '''                if (SItem.Name == "WifiMeter")
                {
                    await UseWifi();
                }
                else if (SItem.Name == "ConnectTo")''')
    text = replace_once(text, "                        SelectedDeviceId = devicePicker.SelectedDeviceId;",
        '''                        if (useXperia) ClearXperia("Bluetooth");
                        useXperia = false;
                        _dataMonitor.AutoReconnect = Properties.Settings.Default.Reconnect;
                        SelectedDeviceId = devicePicker.SelectedDeviceId;''')
    return replace_once(text, "                                iDeviceListC.Remove(SelectedDeviceId);",
        "                                iDeviceListC?.Remove(SelectedDeviceId);")


def patch_mode_layout(text):
    text = replace_once(text,
        """                    <Viewbox Stretch="Uniform" Grid.Row="1" HorizontalAlignment="Center" Height="60" Margin="0,27,0,220" VerticalAlignment="Bottom" Width="320">
                        <TextBlock d:Opacity="0.5" x:Name="AutoRange" Visibility="Visible" VerticalAlignment="Top" Height="60" TextWrapping="Wrap" Text="{lex:LocText AutoRange}"  FontSize="44" FontStretch="Expanded" TextAlignment="Center" FontWeight="Bold"/>
                    </Viewbox>
""", "")
    return place_mode_footer(text)


def place_mode_footer(text):
    text = replace_once(text, 'Title="Bluetooth DMM" Height="172"', 'Title="Bluetooth DMM" Height="270"')
    text = replace_once(text,
        """                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>
            <Grid d:Visibility="Visible" Grid.Row="1" x:Name="TopStackPanel" """.rstrip(),
        """                <RowDefinition Height="*"/>
                <RowDefinition x:Name="MeasurementModeRow" Height="28"/>
                <RowDefinition x:Name="MeasurementMemoRow" Height="70"/>
            </Grid.RowDefinitions>
            <Grid d:Visibility="Visible" Grid.Row="1" x:Name="TopStackPanel" """.rstrip())
    text = replace_once(text, 'x:Name="Display" Grid.Row="0" HorizontalAlignment="Stretch" Margin="0,0,0,-15"',
        'x:Name="Display" Grid.Row="0" HorizontalAlignment="Stretch"')
    return replace_once(text,
        """            </Viewbox>

        </Grid>
        <CheckBox x:Name="Is_Connected" """.rstrip(),
        """            </Viewbox>
            <Border Grid.Row="2" Background="#12161C" BorderBrush="#3C4652" BorderThickness="0,1,0,0">
                <Viewbox StretchDirection="DownOnly" Stretch="Uniform" Margin="8,0">
                    <TextBlock x:Name="MeasurementModeText" d:Text="Переменное напряжение (AC, В) · Авто · True RMS"
                               Foreground="White" FontSize="16" FontWeight="SemiBold" TextAlignment="Center"/>
                </Viewbox>
            </Border>
            <Border Grid.Row="3" Background="#12161C" BorderBrush="#3C4652" BorderThickness="0,1,0,0">
                <Viewbox StretchDirection="DownOnly" Stretch="Uniform" Margin="12,5">
                    <StackPanel Width="500">
                        <TextBlock x:Name="MeasurementInstruction" Foreground="#E3EAF2" FontSize="13"
                                   TextAlignment="Center" TextWrapping="Wrap"/>
                        <TextBlock x:Name="MeasurementWarning" Foreground="#FFD88A" FontSize="13" FontWeight="SemiBold"
                                   TextAlignment="Center" TextWrapping="Wrap" Margin="0,3,0,0"/>
                    </StackPanel>
                </Viewbox>
            </Border>
        </Grid>
        <CheckBox x:Name="Is_Connected" """.rstrip())


def size_mode_footer(text):
    footer_height = "MeasurementModeRow.Height.Value + MeasurementMemoRow.Height.Value"
    text = replace_once(text, "                Height = grid.RowDefinitions[0].ActualHeight;",
        f"                Height = Display.ActualHeight + {footer_height};")
    text = replace_once(text, "                this.Height = 160 + grid.RowDefinitions[0].ActualHeight + 20;",
        f"                this.Height = Display.ActualHeight + {footer_height} + 180;")
    text = replace_once(text, "                    if ((grid.RowDefinitions[0].ActualHeight + 90 > this.ActualHeight))\n                        this.Height = grid.RowDefinitions[0].ActualHeight + 180;",
        f"""                    if (Display.ActualHeight + {footer_height} + 90 > ActualHeight)
                        Height = Display.ActualHeight + {footer_height} + 180;""")
    return replace_once(text, """            if (!wStateChanged && Height < Display.ActualHeight)
                Height = Display.ActualHeight;""",
        f"""            if (!wStateChanged && Display != null && MeasurementModeRow != null && MeasurementMemoRow != null)
            {{
                double displayHeight = Display.ActualHeight + {footer_height};
                if (Height < displayHeight) Height = displayHeight;
            }}""")


def patch_mode_display(text):
    text = replace_once(text, "            InitializeComponent();",
        "            InitializeComponent();\n            SetMeasurementDisplay(null);")
    text = replace_once(text, "        private Tuple<Measurement, DateTimeOffset> mqttReading;",
        "        private Tuple<Measurement, DateTimeOffset> mqttReading;\n        private bool autoRangeActive;")
    text = replace_once(text,
        """private async void DMM_DataParserOnValueChanged(object sender, DataChangedEventArgs arg)
        {
            if (!historyStopping)""",
        """private void SetMeasurementDisplay(Measurement reading)
        {
            MeasurementModeText.Text = reading?.CompactModeText ?? string.Empty;
            var memo = Measurement.ModeMemo(reading?.Mode);
            MeasurementInstruction.Text = memo.Instruction;
            MeasurementWarning.Text = memo.Warning;
        }

        private async void DMM_DataParserOnValueChanged(object sender, DataChangedEventArgs arg)
        {
            Measurement displayReading = null;
            if (!historyStopping)""")
    text = replace_once(text, "                mqttReading = Tuple.Create(reading, arg.ReceivedUtc);",
        "                mqttReading = Tuple.Create(reading, arg.ReceivedUtc);\n                displayReading = reading;")
    text = replace_once(text, "                AutoRange.Visibility = Bool_to_Vis(arg.MyGattCDataAutoRange);",
        "                autoRangeActive = arg.MyGattCDataAutoRange;\n"
        "                SetMeasurementDisplay(displayReading);")
    text = replace_once(text, "                    mqttReading = null;",
        "                    mqttReading = null;\n                    SetMeasurementDisplay(null);")
    return size_mode_footer(text.replace("AutoRange.Visibility.Equals(Visibility.Visible)", "autoRangeActive"))


def patch_mqtt(text):
    text = replace_once(text, "        private MeasurementHistoryWindow historyWindow;",
        """        private MeasurementHistoryWindow historyWindow;
        private readonly LocalMqttBroker localMqttBroker = new LocalMqttBroker();
        private readonly SemaphoreSlim mqttSettingsGate = new SemaphoreSlim(1);
        private Tuple<Measurement, DateTimeOffset> mqttReading;

        private bool UseLocalMqtt =>
            LocalMqttBroker.IsLocal(MQTTSetup.BrokerAddress) && MQTTSetup.BrokerPort == 1883 &&
            !MQTTSetup.UseLogin && !MQTTSetup.isEncrypted;

        private async Task ApplyMqttSettingsAsync()
        {
            await mqttSettingsGate.WaitAsync();
            try
            {
                await StopMqttClientAsync();
                if (historyStopping) return;
                Get_MQTT_Settings();
                if (!MQTTSetup.MQTTEnabled || !UseLocalMqtt)
                    await localMqttBroker.StopAsync();
                if (MQTTSetup.MQTTEnabled)
                {
                    Get_DataList();
                    await Connect();
                }
            }
            finally
            {
                mqttSettingsGate.Release();
            }
        }

        private async Task StopMqttClientAsync()
        {
            ReconnectMqtt = false;
            var previous = client;
            client = null;
            if (previous == null) return;
            previous.ConnectedAsync -= Client_ConnectedAsync;
            previous.DisconnectedAsync -= Client_DisconnectedAsync;
            try
            {
                if (previous.IsConnected) await previous.DisconnectAsync();
            }
            finally
            {
                previous.Dispose();
            }
        }""")
    text = replace_once(text, """            Get_MQTT_Settings();
            if (MQTTSetup.MQTTEnabled)
            {
                Task task = Connect();
                Get_DataList();
            }""", "            Task task = ApplyMqttSettingsAsync();")
    text = replace_once(text, "                await client.ConnectAsync(options, CancellationToken.None);",
        """                if (UseLocalMqtt) await localMqttBroker.EnsureStartedAsync(MQTTSetup.BrokerPort);
                await client.ConnectAsync(options, CancellationToken.None);""")
    text = replace_once(text, """        private Task Client_DisconnectedAsync(MqttClientDisconnectedEventArgs arg)
        {
            Task.Delay(250);
            if (ReconnectMqtt)
                client.ConnectAsync(options);
            d("Mqtt disconnected");
            //dispatcherTimer.Start();
            return Task.CompletedTask;
        }""",
        """        private async Task Client_DisconnectedAsync(MqttClientDisconnectedEventArgs arg)
        {
            if (!ReconnectMqtt) return;
            var active = client;
            var previousOptions = options;
            await Task.Delay(750);
            if (!ReconnectMqtt || active == null || !ReferenceEquals(client, active)) return;
            try { await active.ConnectAsync(previousOptions); }
            catch (Exception ex) { d("Ошибка повторного подключения MQTT: " + ex.Message); }
        }""")
    text = replace_once(text, """            if (client != null && client.IsConnected)
            {
                ReconnectMqtt = false;
                await client.DisconnectAsync();
            }
            m_notifyIcon.Dispose();""",
        """            await mqttSettingsGate.WaitAsync();
            try
            {
                await StopMqttClientAsync();
                await localMqttBroker.StopAsync();
            }
            finally { mqttSettingsGate.Release(); }
            m_notifyIcon.Dispose();""")
    text = replace_once(text, """                measurementHistory.Observe(reading, arg.ReceivedUtc, arg.ReceivedTicks,
                    SelectedDeviceName, SelectedDeviceId);
            }
            await RunOnUiThread(() =>
            {""",
        """                measurementHistory.Observe(reading, arg.ReceivedUtc, arg.ReceivedTicks,
                    SelectedDeviceName, SelectedDeviceId);
                mqttReading = Tuple.Create(reading, arg.ReceivedUtc);
            }
            await RunOnUiThread(() =>
            {""")
    text = replace_once(text, """                    dispatcherTimer.Stop();
                    Is_Connected.IsChecked = false;""",
        """                    dispatcherTimer.Stop();
                    mqttReading = null;
                    Is_Connected.IsChecked = false;""")
    text = replace_once(text, """                    Task task = Publish($"{MQTTSetup.ClientId}{Mac}/{MQTTSetup.Topic}", Create_MQTTString(),false);""",
        """                    var reading = mqttReading;
                    var topic = $"{MQTTSetup.ClientId}{Mac}/{MQTTSetup.Topic}";
                    if (reading != null && UseLocalMqtt && topic == "BT_DMM/Values" && !MQTTSetup.UseSeperatedValues)
                    {
                        Task task = Publish(topic, LocalMqttBroker.MeasurementMessage(reading.Item1, reading.Item2, SelectedDeviceName), false);
                    }
                    else if (reading != null)
                    {
                        Task task = Publish(topic, Create_MQTTString(), false);
                    }""")
    text = replace_once(text, """                if (Properties.MQTT.Default.MQTTEnabled)
                {
                    Get_MQTT_Settings();
                    Get_DataList();
                    if (client != null && client.IsConnected)
                    {
                        ReconnectMqtt = false;
                        client.DisconnectAsync();
                    }
                    Task.Run(() =>
                    {
                        try
                        {
                            Task task = Connect();
                        }
                        catch (Exception ex)
                        {
                            //MQTT Connection Error
                            d("MQTT Connection Error");
                            MessageBox.Show(ex.Message);
                        }
                    });
                }""", "                await ApplyMqttSettingsAsync();")
    return replace_once(text, "private void SettingBtn_Click(object sender, RoutedEventArgs e)",
        "private async void SettingBtn_Click(object sender, RoutedEventArgs e)")


def patch_picker(app):
    def patch_code(text):
        text = replace_once(text, "        private BluetoothDLL.Bluetooth.DeviceWatcher _unpairedWatcher;",
            """        private BluetoothDLL.Bluetooth.DeviceWatcher _unpairedWatcher;
        private System.ComponentModel.ICollectionView devicesView;
        private HashSet<string> ignored;
        private readonly string ignoredPath = Path.Combine(MeasurementHistory.StorageDirectory, "ignored-devices.txt");

        private static bool LooksLikeMeter(string name)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(name ?? "",
                @"(?i)^(Bluetooth DMM|BDM|ANENG|ZOYI|ZOTEK|BSIDE|B-SIDE|OWON|UNI-T|VOLTCRAFT|AICARE|HOKI|ZT[- ]?\\d|AN9002)(?:.*)$");
        }

        private string DeviceKey(WatcherDevice device)
        {
            return Convert.ToString(device.MacAdr, System.Globalization.CultureInfo.InvariantCulture) is string mac
                && !string.IsNullOrWhiteSpace(mac) ? mac : device.Id;
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            devicesView?.Refresh();
        }

        private void SaveIgnored(HashSet<string> updated)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ignoredPath));
                var temporary = ignoredPath + ".tmp";
                File.WriteAllLines(temporary, updated);
                if (File.Exists(ignoredPath)) File.Replace(temporary, ignoredPath, null);
                else File.Move(temporary, ignoredPath);
                ignored = updated;
                devicesView.Refresh();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Скрытые устройства", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void IgnoreSelected(object sender, RoutedEventArgs e)
        {
            if (!(unpairedListView.SelectedItem is WatcherDevice device))
            {
                MessageBox.Show(this, "Выберите устройство, которое нужно скрыть.");
                return;
            }
            var updated = new HashSet<string>(ignored, StringComparer.OrdinalIgnoreCase) { DeviceKey(device) };
            SaveIgnored(updated);
        }

        private void RestoreIgnored(object sender, RoutedEventArgs e)
        {
            SaveIgnored(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            ShowAllDevices.IsChecked = true;
        }""")
        text = replace_once(text, "            this.DataContext = this;",
            """            this.DataContext = this;
            ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(ignoredPath)) ignored.UnionWith(File.ReadAllLines(ignoredPath));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Скрытые устройства", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            devicesView = System.Windows.Data.CollectionViewSource.GetDefaultView(UnpairedCollection);
            devicesView.Filter = item => item is WatcherDevice device && !ignored.Contains(DeviceKey(device))
                && (ShowAllDevices.IsChecked == true || DeviceListC.ContainsKey(device.Id) || LooksLikeMeter(device.Name));""")
        text = replace_once(text, "                e.Device.GlyphImage =",
            """                if (UnpairedCollection.Any(device => device.Id == e.Device.Id)) return;
                if (e.Device.Name?.Trim() == "Unknown Device") e.Device.Name = "Неизвестное устройство";
                e.Device.GlyphImage =""")
        text = replace_once(text, '(Device Known as {DeviceListC[e.Device.Id]})', '(сохранено как {DeviceListC[e.Device.Id].Name})')
        return text
    def patch_layout(text):
        text = replace_once(text, 'Height="490.415"', 'Height="534"')
        return replace_once(text, '            <Border BorderBrush="AntiqueWhite"',
            '''            <WrapPanel Margin="0,0,0,8">
                <CheckBox x:Name="ShowAllDevices" Content="Показать все" Checked="FilterChanged" Unchecked="FilterChanged"
                          VerticalAlignment="Center" Margin="0,0,10,0" />
                <Button Content="Скрыть выбранное" Click="IgnoreSelected" Padding="7,3" Margin="0,0,5,0" />
                <Button Content="Вернуть скрытые" Click="RestoreIgnored" Padding="7,3" />
            </WrapPanel>
            <Border BorderBrush="AntiqueWhite"''')
    edit(app / "DevicePicker.xaml.cs", patch_code)
    edit(app / "DevicePicker.xaml", patch_layout)


def translate(app, project):
    xaml = {}
    code = {}
    resource = {}
    groups = {"xaml": xaml, "code": code, "resource": resource}
    for line in (project / "ru.txt").read_text(encoding="utf-8-sig").splitlines():
        if line.startswith("[") and line.endswith("]"):
            group = groups[line[1:-1]]
        elif line and not line.startswith("#"):
            key, value = line.split("\t", 1)
            group[key] = value

    for path in app.glob("*.xaml"):
        edit(path, lambda text: re.sub(r'(?<![:\w])(Content|Title|Text|Header|ToolTip|Label)="([^"]+)"',
            lambda m: f'{m[1]}="{xaml.get(m[2], m[2])}"', text))
    for path in app.glob("*.cs"):
        edit(path, lambda text: re.sub(r'"([^"\n]*)"',
            lambda m: '"' + code.get(m[1], m[1]) + '"', text))
    for path in [app / "Properties/Resources.ru.resx", app.parent / "Bluetooth.Dmm/Properties/Resources.ru.resx"]:
        def fix_resources(text):
            def fix(match):
                key, value = match[1], match[3]
                return match[0].replace("<value>" + value + "</value>",
                    "<value>" + resource.get(key, value) + "</value>", 1)
            return re.sub(r'<data name="([^"]+)"([^>]*>\s*<value>)(.*?)</value>\s*</data>',
                fix, text, flags=re.DOTALL)
        edit(path, fix_resources)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("upstream", type=Path)
    wpf = parser.parse_args().upstream / "BluetoothDMM WPF"
    app = wpf / "BluetoothDMM"
    project = Path(__file__).parent
    patch_capture(wpf)
    patch_main(app)
    patch_picker(app)
    translate(app, project)
    edit(app / "MainWindow.xaml.cs", lambda text: replace_once(
        replace_once(text,
            'client.Repository.Release.GetAll("webspiderteam", "Bluetooth-DMM-For-Windows")',
            'client.Repository.Release.GetAll("RikiFam", "zt300ab-wifi-dmm")'),
        'var _prefix = "WPFRelease";', 'var _prefix = "v";'))
    edit(app / "MainWindow.xaml.cs", lambda text: replace_once(text,
        'version.Text = "V " + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString().Substring(0,4);',
        'version.Text = "v0.2.0";'))
    edit(app / "MainWindow.xaml.cs", lambda text: replace_once(text,
        'new Version(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString().Substring(0, 4))',
        'System.Reflection.Assembly.GetExecutingAssembly().GetName().Version'))
    edit(app / "Properties/AssemblyInfo.cs", lambda text: text.replace(
        'AssemblyVersion("1.28.0.0")', 'AssemblyVersion("0.2.0.0")').replace(
        'AssemblyFileVersion("1.28.0.0")', 'AssemblyFileVersion("0.2.0.0")'))
    edit(app / "App.xaml.cs", lambda text: replace_once(text,
        "            Application.Current.DispatcherUnhandledException +=",
        "            if (!StartSingleInstance()) { Shutdown(); return; }\n"
        "            Application.Current.DispatcherUnhandledException +="))
    for name in ("MeasurementHistory.cs", "MeasurementHistoryWindow.cs", "LocalMqttBroker.cs", "Xperia.cs", "WifiSettings.cs"):
        shutil.copyfile(project / name, app / name)
    edit(app / "BluetoothDMM.csproj", lambda text: replace_once(text, '    <Reference Include="System.Xml" />',
        '    <Reference Include="System.Xml" />\n    <Reference Include="System.Web.Extensions" />'))
    edit(app / "BluetoothDMM.csproj", lambda text: replace_once(text, '    <Compile Include="MainWindow.xaml.cs">',
        '    <Compile Include="LocalMqttBroker.cs" />\n    <Compile Include="MeasurementHistory.cs" />\n    <Compile Include="MeasurementHistoryWindow.cs" />\n'
        '    <Compile Include="WifiSettings.cs" />\n    <Compile Include="Xperia.cs" />\n    <Compile Include="MainWindow.xaml.cs">'))
    winrt = '<HintPath>$(WinRtFrameworkAssembly)</HintPath>\n      <Private>true</Private>'
    edit(app / "BluetoothDMM.csproj", lambda text: re.sub(
        r'<HintPath>[^<]*Framework\\.NETCore\\v4.5\\System.Runtime.WindowsRuntime.dll</HintPath>', winrt, text))
    edit(wpf / "Bluetooth.Dmm/Bluetooth.Dmm.csproj", lambda text: replace_once(text,
        '    <Reference Include="System.Runtime.InteropServices.WindowsRuntime" />',
        '    <Reference Include="System.Runtime.InteropServices.WindowsRuntime" />\n'
        '    <Reference Include="System.Runtime.WindowsRuntime">\n      ' + winrt + '\n    </Reference>'))


if __name__ == "__main__":
    main()
