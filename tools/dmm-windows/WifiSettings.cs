using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace BluetoothDMM
{
    internal sealed class WifiSettings
    {
        public string Address { get; set; }
        private static string PathName => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "ZT300AB-WifiDMM", "wifi.json");

        internal static WifiSettings Load()
        {
            try { return new JavaScriptSerializer().Deserialize<WifiSettings>(File.ReadAllText(PathName)) ?? new WifiSettings(); }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidOperationException)
            { return new WifiSettings(); }
        }

        internal static bool ValidAddress(string address) =>
            IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork &&
            (ip.GetAddressBytes()[0] == 10 ||
             (ip.GetAddressBytes()[0] == 172 && ip.GetAddressBytes()[1] >= 16 && ip.GetAddressBytes()[1] <= 31) ||
             (ip.GetAddressBytes()[0] == 192 && ip.GetAddressBytes()[1] == 168));

        internal bool Edit(Window owner)
        {
            var form = new Window { Title = "Подключение по Wi-Fi", Owner = owner,
                Width = 430, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var body = new StackPanel { Margin = new Thickness(20) };
            body.Children.Add(new TextBlock { Text = "Адрес телефона-моста", Margin = new Thickness(0,0,0,8) });
            var input = new TextBox { Text = Address ?? "", MinHeight = 32, FontSize = 17 };
            body.Children.Add(input);
            body.Children.Add(new TextBlock { Text = "Адрес показан в приложении «Мультиметр · мост».\nОба устройства должны быть в домашней сети.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,16) });
            var save = new Button { Content = "Подключиться", MinHeight = 34, IsDefault = true };
            save.Click += (sender, args) =>
            {
                if (!ValidAddress(input.Text.Trim()))
                { MessageBox.Show(form, "Укажите IPv4-адрес телефона в домашней сети."); return; }
                var address = input.Text.Trim();
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(PathName));
                    File.WriteAllText(PathName, new JavaScriptSerializer().Serialize(new WifiSettings { Address = address }),
                        new UTF8Encoding(false));
                    Address = address;
                    form.DialogResult = true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { MessageBox.Show(form, "Не удалось сохранить адрес. " + ex.Message); }
            };
            body.Children.Add(save);
            form.Content = body;
            return form.ShowDialog() == true;
        }
    }
}
