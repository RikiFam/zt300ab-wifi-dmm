using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using BluetoothDMM;
using MQTTnet;
using MQTTnet.Client;

internal static class LocalMqttTests
{
    private static void Check(bool success, string description)
    {
        if (!success) throw new InvalidOperationException(description);
    }

    private static void Main() => RunAsync().GetAwaiter().GetResult();

    private static async Task RunAsync()
    {
        Check(LocalMqttBroker.IsLocal("localhost") && LocalMqttBroker.IsLocal("127.0.0.1") &&
              LocalMqttBroker.IsLocal("[::1]") && !LocalMqttBroker.IsLocal("0.0.0.0"), "localhost detection");

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var broker = new LocalMqttBroker();
        try
        {
            await broker.EnsureStartedAsync(port);
            CheckListeners(port, endpoints => endpoints.Length == 1, "leave a running local broker alone");
        }
        finally { listener.Stop(); }

        try
        {
            await broker.EnsureStartedAsync(port);
            await broker.EnsureStartedAsync(port);
            CheckListeners(port, endpoints => endpoints.Length > 0 &&
                endpoints.All(endpoint => IPAddress.IsLoopback(endpoint.Address)), "listen only on this computer");

            using (var publisher = new MqttFactory().CreateMqttClient())
            using (var subscriber = new MqttFactory().CreateMqttClient())
            using (var timeout = new CancellationTokenSource(5000))
            {
                const string topic = "BT_DMM/Values";
                var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                subscriber.ApplicationMessageReceivedAsync += message =>
                {
                    if (message.ApplicationMessage.Topic == topic)
                        received.TrySetResult(Encoding.UTF8.GetString(message.ApplicationMessage.Payload));
                    return Task.CompletedTask;
                };
                await subscriber.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port)
                    .WithClientId("BT_DMM_test_subscriber").Build(), timeout.Token);
                await subscriber.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter(topic).Build(), timeout.Token);
                await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port)
                    .WithClientId("BT_DMM_test_publisher").Build(), timeout.Token);
                var time = DateTimeOffset.UtcNow;
                var reading = Measurement.Create(".0L", "MΩ", "", "", true, false, false, "", "");
                await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic)
                    .WithPayload(LocalMqttBroker.MeasurementMessage(reading, time, "ZT-300AB")).Build(), timeout.Token);
                var completed = await Task.WhenAny(received.Task, Task.Delay(2500, timeout.Token));
                Check(completed == received.Task, "local MQTT message not delivered");
                var json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(await received.Task);
                Check((string)json["ValueS"] == "OL" && json["ValueF"] == null && (string)json["Range"] == "MΩ" &&
                      (string)json["Mode"] == "Сопротивление" && (bool)json["AutoRange"] &&
                      (string)json["Time"] == time.ToString("o"), "old topic received a real measurement and metadata");
                await publisher.DisconnectAsync();
                await subscriber.DisconnectAsync();
            }
        }
        finally { await broker.StopAsync(); }

        listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
        Console.WriteLine("Local MQTT tests passed");
    }

    private static void CheckListeners(int port, Func<IPEndPoint[], bool> condition, string description)
    {
        try
        {
            var endpoints = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Where(endpoint => endpoint.Port == port).ToArray();
            Check(condition(endpoints), description);
        }
        catch (NetworkInformationException)
        {
            Console.WriteLine("Listener list restricted: " + description);
        }
    }
}
