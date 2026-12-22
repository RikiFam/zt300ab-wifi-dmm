using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MQTTnet;
using MQTTnet.Server;

namespace BluetoothDMM
{
    internal sealed class LocalMqttBroker
    {
        private MqttServer server;

        internal static bool IsLocal(string host)
        {
            host = (host ?? "").Trim().Trim('[', ']');
            return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
        }

        public async Task EnsureStartedAsync(int port)
        {
            if (server != null || HasListener(port)) return;
            var options = new MqttServerOptionsBuilder().WithDefaultEndpoint()
                .WithDefaultEndpointPort(port)
                .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback)
                .WithDefaultEndpointBoundIPV6Address(IPAddress.IPv6Loopback)
                .WithoutEncryptedEndpoint().Build();
            var instance = new MqttFactory().CreateMqttServer(options);
            try
            {
                await instance.StartAsync().ConfigureAwait(false);
                server = instance;
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                instance.Dispose(); // A broker was started by another process.
            }
            catch
            {
                instance.Dispose();
                throw;
            }
        }

        private static bool HasListener(int port)
        {
            try
            {
                return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint =>
                    endpoint.Port == port && (IPAddress.IsLoopback(endpoint.Address) ||
                    endpoint.Address.Equals(IPAddress.Any) || endpoint.Address.Equals(IPAddress.IPv6Any)));
            }
            catch (NetworkInformationException)
            {
                // In a restricted process, let the socket binding detect a competing listener.
                return false;
            }
        }

        public async Task StopAsync()
        {
            var instance = server;
            server = null;
            if (instance == null) return;
            try { await instance.StopAsync().ConfigureAwait(false); }
            finally { instance.Dispose(); }
        }

        internal static string MeasurementMessage(Measurement reading, DateTimeOffset received, string device)
        {
            double baseValue;
            double value = 0;
            bool valid = reading.PlotValue(out baseValue) &&
                double.TryParse(reading.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            return new JavaScriptSerializer().Serialize(new
            {
                Time = received.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                Device = device,
                ValueS = reading.Value,
                ValueF = valid ? (double?)value : null,
                BaseVal = valid ? (double?)baseValue : null,
                BaseSym = Measurement.BaseUnit(reading.Unit),
                Range = reading.Unit,
                RangeLimit = reading.Range,
                Current = reading.Current,
                AutoRange = reading.AutoRange,
                Mode = reading.Mode,
                Flags = reading.Flags
            });
        }
    }
}
