using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using BluetoothDMM;

internal static class HistoryTests
{
    private static void Check(bool success, string description)
    {
        if (!success) throw new InvalidOperationException(description);
    }

    private static Measurement Sample(string value, string unit, bool automatic = true, string current = null) =>
        Measurement.Create(value, unit, "", current, automatic, false, false, "", "");

    public static void Main(string[] args)
    {
        var root = args.Single();
        var legacy = Path.Combine(root, "legacy");
        Directory.CreateDirectory(legacy);
        var file = Path.Combine(legacy, "history.jsonl");
        File.WriteAllText(file,
            "{\"Id\":4,\"Time\":\"2026-01-03T13:00:00+03:00\",\"Value\":\"12.1\",\"Unit\":\"kΩ\",\"Note\":\"first\"}\n" +
            "{\"Id\":4,\"Time\":\"2026-01-03T13:00:00+03:00\",\"Value\":\"12.1\",\"Unit\":\"kΩ\",\"Note\":\"corrected\"}\n" +
            "{malformed", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(legacy, "changes.jsonl"),
            "{\"Time\":\"2026-01-03T13:00:00+03:00\",\"Value\":\"12.1\",\"Unit\":\"kΩ\"}\n" +
            "{\"Time\":\"2026-01-03T13:00:01+03:00\",\"Value\":\"OL\",\"Unit\":\"kΩ\"}\n", new UTF8Encoding(false));

        var log = new MeasurementHistory(Path.Combine(root, "new"), legacy);
        var start = DateTimeOffset.UtcNow;
        long tick = Stopwatch.GetTimestamp();
        long step = Stopwatch.Frequency / 10;
        log.Observe(Sample("12.34", "kΩ"), start, tick, "ZT-300AB", "meter");
        log.Observe(Sample("12.34", "kΩ"), start.AddMilliseconds(10), tick + step, "ZT-300AB", "meter");
        log.Observe(Sample("12.34", "kΩ", false), start.AddMilliseconds(20), tick + 2 * step, "ZT-300AB", "meter");
        log.Observe(Sample("12.34", "mV", false, "DC"), start.AddMilliseconds(30), tick + 3 * step, "ZT-300AB", "meter");
        log.Observe(Sample(".0L", "mV", false, "DC"), start.AddMilliseconds(40), tick + 4 * step, "ZT-300AB", "meter");
        log.Mark("Test point");
        log.Connection(false, "ZT-300AB", "meter");
        File.AppendAllText(log.FilePath, "{partial");
        log.NewSession("Second run");

        var reopened = new MeasurementHistory(Path.Combine(root, "new"), legacy).Read();
        var samples = reopened.Where(row => row.Source == "Bluetooth" && row.Kind == MeasurementHistory.Sample).ToArray();
        Check(samples.Length == 4, "identical frames ignored; mode and range changes recorded");
        Check(samples[0].Reading.Mode == "Сопротивление" && samples[0].Reading.PlotValue(out double r) && r == 12340,
            "resistance remains in ohms after normalization");
        Check(samples[1].Reading.AutoRange == false && samples[1].Reading.Range == null,
            "missing numeric range is preserved as unknown");
        Check(samples[2].Reading.Mode == "Напряжение DC" && samples[2].Reading.DisplayResolution == "0.01",
            "voltage mode and displayed resolution");
        Check(samples[3].Reading.Value == "OL" && !samples[3].Reading.PlotValue(out _), "OL is not numeric zero");
        Check(Math.Abs(samples[3].ElapsedMs.Value - 400) < 1 && samples[0].Utc == start.ToString("o"),
            "acquisition timestamp and monotonic offset persisted separately");
        Check(reopened.Count(row => row.Kind == MeasurementHistory.Disconnected) == 1, "disconnect event");
        Check(reopened.Any(row => row.Note == "Second run"), "recovery after a partial trailing line");
        var old = reopened.Where(row => row.Session.StartsWith("legacy-")).ToArray();
        Check(old.Length == 2 && old.Any(row => row.Note == "corrected"), "legacy rename and deduplication");
        Check(File.ReadAllText(file).EndsWith("{malformed"), "legacy files are read-only");
        Check(Measurement.SupportedModes.Count == 14 && Measurement.SupportedModes.Contains("Ток AC")
            && Measurement.SupportedModes.Contains("Бесконтактная проверка"), "full mode list without readings");
        Check(Sample("1", "mA", true, "AC").Mode == "Ток AC"
            && Sample("50", "%").Mode == "Коэффициент заполнения"
            && Measurement.Create("EF", "", "NCV", null, null, false, false, null, null).Mode == "Бесконтактная проверка",
            "mode mapping retains current type, duty cycle and NCV");
        var labels = new[]
        {
            Tuple.Create(Sample("50", "kΩ"), "Сопротивление (кОм) · Авто"),
            Tuple.Create(Sample("0.5", "mV", false, "AC"), "Переменное напряжение (AC, мВ) · Ручной диапазон"),
            Tuple.Create(Sample("0.5", "V", true, "DC"), "Постоянное напряжение (DC, В) · Авто"),
            Tuple.Create(Sample("0", "µA", true, "DC"), "Постоянный ток (DC, мкА) · Авто"),
            Tuple.Create(Sample("0", "mA", true, "AC"), "Переменный ток (AC, мА) · Авто"),
            Tuple.Create(Measurement.Create("OL", "V", "", "", false, true, false, "", ""), "Диод (В)"),
            Tuple.Create(Measurement.Create("OL", "V", "", "", false, true, true, "", ""), "Диод + прозвонка (В)"),
            Tuple.Create(Measurement.Create("OL", "Ω", "", "", false, false, true, "", ""), "Прозвонка (Ом)"),
            Tuple.Create(Sample("1", "nF"), "Ёмкость (нФ) · Авто"),
            Tuple.Create(Sample("1", "kHz"), "Частота (кГц)"),
            Tuple.Create(Sample("50", "%"), "Коэффициент заполнения (%)"),
            Tuple.Create(Sample("25", "°C"), "Температура (°C)"),
            Tuple.Create(Sample("77", "°F"), "Температура (°F)"),
            Tuple.Create(Sample("EF", ""), "Бесконтактная проверка напряжения (NCV)"),
            Tuple.Create(Sample("AUTO", "", false), "Автовыбор режима (AUTO)"),
            Tuple.Create(
                Measurement.Create("1", "V", "", "AC", true, false, false, "УДЕРЖ., ОТН., МАКС., СКЗ", ""),
                "Переменное напряжение (AC, В) · Авто · Удержание (HOLD) · Относительное (REL) · Максимум (MAX) · True RMS")
        };
        foreach (var label in labels)
            Check(label.Item1.CompactModeText == label.Item2, "wrong compact label: " + label.Item1.CompactModeText);
        Check(Measurement.SupportedModes.All(mode => labels.Any(label => label.Item1.Mode == mode)),
            "covered each supported mode");
        var noMode = Measurement.ModeMemo(null);
        foreach (var mode in Measurement.SupportedModes)
        {
            var memo = Measurement.ModeMemo(mode);
            Check(!string.IsNullOrWhiteSpace(memo.Instruction) && !string.IsNullOrWhiteSpace(memo.Warning) &&
                memo.Instruction != noMode.Instruction, "specific memo for " + mode);
        }
        foreach (var mode in new[] { "Сопротивление", "Прозвонка", "Диод", "Диод + прозвонка", "Ёмкость" })
            Check(Measurement.ModeMemo(mode).Warning.Contains("Обесточьте"), "power warning for " + mode);
        Check(Measurement.ModeMemo("Ток DC").Instruction.Contains("в разрыв") &&
            Measurement.ModeMemo("Ток AC").Warning.Contains("розетке"), "series connection and outlet warning");
        Check(Measurement.ModeMemo("Бесконтактная проверка").Warning.Contains("Отсутствие сигнала NCV"),
            "NCV cannot confirm absence of voltage");
        Check(Measurement.ModeMemo("Неизвестный режим") == noMode, "same safe memo for unknown mode and disconnection");
        Func<long, MeasurementEvent> remote = id => new MeasurementEvent {
            Schema = 1, Source = MeasurementHistory.XperiaSource, Sequence = id,
            Session = "xperia-test", Utc = start.ToString("o"), ElapsedMs = 100 * id,
            Device = "ZT-300AB", DeviceId = "meter", Kind = MeasurementHistory.Sample,
            Reading = Sample(id.ToString(), "kΩ")
        };
        Check(log.XperiaCursor == 0, "local sessions do not affect the Wi-Fi cursor");
        log.ImportXperia(remote(1));
        log.ImportXperia(remote(1));
        bool rejected = false;
        try { log.ImportXperia(remote(3)); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected && log.XperiaCursor == 1, "reject a gap without skipping missing readings");
        log.XperiaLive(remote(1));
        log.Mark("Wi-Fi point");
        var resumed = new MeasurementHistory(Path.Combine(root, "new"), legacy);
        Check(resumed.XperiaCursor == 1, "recover cursor after a local annotation and restart");
        resumed.ImportXperia(remote(1));
        var competitor = new MeasurementHistory(Path.Combine(root, "new"), legacy);
        Check(competitor.XperiaCursor == 1, "second reader starts at the same cursor");
        resumed.ImportXperia(remote(2));
        competitor.ImportXperia(remote(2));
        Check(competitor.XperiaCursor == 2, "stale writer catches up inside the file lock");
        var synced = resumed.Read();
        Check(synced.Count(row => row.Source == MeasurementHistory.XperiaSource) == 2 &&
            synced.Any(row => row.Note == "Wi-Fi point") &&
            synced.Count(row => row.Source == "Bluetooth" && row.Kind == MeasurementHistory.Sample) == 4,
            "Wi-Fi resume keeps local notes and Bluetooth samples without duplicates");
        var same = remote(3);
        same.Reading = remote(2).Reading;
        competitor.ImportXperia(same);
        resumed.ImportXperia(remote(3));
        Check(resumed.Read().Count(row => row.Source == MeasurementHistory.XperiaSource) == 3,
            "equal readings with distinct event numbers remain separate");
        resumed.HubSource = MeasurementHistory.XperiaSource + " · another hub";
        Check(resumed.XperiaCursor == 0, "another hub starts its own import cursor");
        var another = remote(1);
        another.Source = resumed.HubSource;
        resumed.ImportXperia(another);
        Check(resumed.XperiaCursor == 1, "same event number in another hub is retained");
        resumed.HubSource = MeasurementHistory.XperiaSource;
        Check(resumed.XperiaCursor == 3, "returning hub restores its own cursor");
        Console.WriteLine("History tests passed");
    }
}
