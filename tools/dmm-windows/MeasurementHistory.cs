using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace BluetoothDMM
{
    internal sealed class Measurement
    {
        public static readonly IReadOnlyList<string> SupportedModes = Array.AsReadOnly(new[]
        {
            "Напряжение DC", "Напряжение AC", "Ток DC", "Ток AC", "Сопротивление", "Прозвонка", "Диод", "Диод + прозвонка",
            "Ёмкость", "Частота", "Коэффициент заполнения", "Температура", "Бесконтактная проверка", "Автовыбор измерения"
        });

        public string Value { get; set; }
        public string Display { get; set; }
        public string Unit { get; set; }
        public string Mode { get; set; }
        public string Function { get; set; }
        public string Current { get; set; }
        public string Range { get; set; }
        public bool? AutoRange { get; set; }
        public string Flags { get; set; }
        public string Secondary { get; set; }
        public string DisplayResolution { get; set; }

        [ScriptIgnore]
        public string RangeText => Range ?? (AutoRange == true ? "Авто" :
            AutoRange == false ? "Ручной, предел неизвестен" : "Неизвестен");

        [ScriptIgnore]
        public string CompactModeText
        {
            get
            {
                string name;
                string signal = null;
                string unit = RussianUnit(Unit);
                switch (Mode)
                {
                    case "Напряжение DC": name = "Постоянное напряжение"; signal = "DC"; break;
                    case "Напряжение AC": name = "Переменное напряжение"; signal = "AC"; break;
                    case "Ток DC": name = "Постоянный ток"; signal = "DC"; break;
                    case "Ток AC": name = "Переменный ток"; signal = "AC"; break;
                    case "Бесконтактная проверка": name = "Бесконтактная проверка напряжения"; signal = "NCV"; break;
                    case "Автовыбор измерения": return "Автовыбор режима (AUTO)";
                    case "Неизвестный режим": return "Режим не определён";
                    default: name = Mode; break;
                }

                var details = new[] { signal, unit }.Where(text => !string.IsNullOrEmpty(text)).ToArray();
                var parts = new List<string> { details.Length == 0 ? name : name + " (" + string.Join(", ", details) + ")" };
                var baseUnit = BaseUnit(Unit);
                bool adjustable = Mode != "Диод" && Mode != "Прозвонка" && Mode != "Диод + прозвонка" &&
                    Mode != "Бесконтактная проверка" && (baseUnit == "Ω" || baseUnit == "V" || baseUnit == "A" || baseUnit == "F");
                if (adjustable && AutoRange.HasValue) parts.Add(AutoRange.Value ? "Авто" : "Ручной диапазон");

                foreach (var flag in (Flags ?? "").Split(',').Select(text => text.Trim()))
                {
                    switch (flag)
                    {
                        case "СКЗ": parts.Add("True RMS"); break;
                        case "УДЕРЖ.": parts.Add("Удержание (HOLD)"); break;
                        case "ОТН.": parts.Add("Относительное (REL)"); break;
                        case "МИН.": parts.Add("Минимум (MIN)"); break;
                        case "МАКС.": parts.Add("Максимум (MAX)"); break;
                        case "ПИК": parts.Add("Пик (PEAK)"); break;
                        case "ПУСК.": parts.Add("Пусковой ток (INRUSH)"); break;
                    }
                }
                return string.Join(" · ", parts);
            }
        }

        public static (string Instruction, string Warning) ModeMemo(string mode)
        {
            const string unpowered = "Обесточьте цепь и разрядите конденсаторы перед проверкой.";
            const string voltage = "Проверьте пределы прибора и щупов. Не используйте входы тока.";
            const string current = "Обесточьте цепь перед подключением. Не подключайте к розетке.";
            const string frequency = "Проверьте предел сигнала. В положении Hz/% не подключайте к сети.";
            switch (mode)
            {
                case "Напряжение DC":
                    return ("Напряжение батарей и блоков питания. COM и VΩHz, параллельно двум точкам.", voltage);
                case "Напряжение AC":
                    return ("Переменное напряжение. COM и VΩHz, параллельно двум точкам.", voltage);
                case "Ток DC":
                    return ("Постоянный ток. COM и вход тока нужного диапазона, только в разрыв цепи.", current);
                case "Ток AC":
                    return ("Переменный ток. COM и вход тока нужного диапазона, только в разрыв цепи.", current);
                case "Сопротивление":
                    return ("Измеряет сопротивление между двумя точками. Используйте COM и VΩHz.", unpowered);
                case "Прозвонка":
                    return ("Звуком сообщает о малом сопротивлении между щупами COM и VΩHz.", unpowered);
                case "Диод":
                    return ("Измеряет падение напряжения на диоде. Красный щуп VΩHz к аноду, COM к катоду.", unpowered);
                case "Диод + прозвонка":
                    return ("Показывает падение напряжения на диоде и может подавать звук. COM и VΩHz.", unpowered);
                case "Ёмкость":
                    return ("Измеряет ёмкость конденсатора. COM и VΩHz, соблюдайте полярность.", unpowered);
                case "Частота":
                    return ("Число периодов в секунду. В положении Hz/% используйте COM и VΩHz.", frequency);
                case "Коэффициент заполнения":
                    return ("Доля активной части периода. В положении Hz/% используйте COM и VΩHz.", frequency);
                case "Температура":
                    return ("Измеряет температуру термопарой. Подключите её к COM и VΩHz.", "Не касайтесь термопарой деталей под напряжением.");
                case "Бесконтактная проверка":
                    return ("Обнаруживает переменное поле. Поднесите датчик прибора без щупов.", "Отсутствие сигнала NCV не подтверждает отсутствие напряжения.");
                case "Автовыбор измерения":
                    return ("AUTO распознаёт напряжение, сопротивление или прозвонку. Используйте COM и VΩHz.",
                        "Для проверки отсутствия опасного напряжения используйте двухполюсный указатель.");
                default:
                    return ("Ожидание данных о режиме мультиметра.", "Перед подключением щупов проверьте режим и гнёзда на приборе.");
            }
        }

        private static string RussianUnit(string unit)
        {
            var baseUnit = BaseUnit(unit);
            string label;
            switch (baseUnit)
            {
                case "V": label = "В"; break;
                case "A": label = "А"; break;
                case "Ω": label = "Ом"; break;
                case "F": label = "Ф"; break;
                case "Hz": label = "Гц"; break;
                case "°C":
                case "°F":
                case "%": return baseUnit;
                default: return null;
            }
            if (unit == baseUnit) return label;
            switch (unit[0])
            {
                case 'p': return "п" + label;
                case 'n': return "н" + label;
                case 'u':
                case 'μ': return "мк" + label;
                case 'm': return "м" + label;
                case 'k': return "к" + label;
                case 'M': return "М" + label;
                case 'G': return "Г" + label;
                default: return label;
            }
        }

        public bool Matches(Measurement other)
        {
            return other != null && Display == other.Display && Value == other.Value &&
                   Unit == other.Unit && Mode == other.Mode && Function == other.Function &&
                   Current == other.Current && Range == other.Range && AutoRange == other.AutoRange &&
                   Flags == other.Flags && Secondary == other.Secondary && DisplayResolution == other.DisplayResolution;
        }

        public static Measurement Create(string display, string unit, string function, string current,
            bool? autoRange, bool diode, bool continuity, string flags, string secondary)
        {
            display = (display ?? "").Trim();
            unit = (unit ?? "").Trim().Replace('Ω', 'Ω').Replace('µ', 'μ');
            var digits = display.Replace(',', '.').Replace('−', '-');
            var status = digits.Replace(".", "").Replace(" ", "").ToUpperInvariant();
            double number;
            var numeric = double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                && !double.IsNaN(number) && !double.IsInfinity(number);
            return new Measurement
            {
                Display = display,
                Value = status == "OL" || status == "0L" ? "OL" : numeric ? digits : display,
                Unit = unit,
                Mode = DetermineMode(display, unit, function, current, diode, continuity),
                Function = function,
                Current = current,
                AutoRange = autoRange,
                Flags = flags,
                Secondary = secondary,
                DisplayResolution = numeric ? Resolution(digits) : null
            };
        }

        private static string Resolution(string digits)
        {
            int point = digits.IndexOf('.');
            if (point < 0) return "1";
            return "0." + new string('0', Math.Max(0, digits.Length - point - 2)) + "1";
        }

        private static string DetermineMode(string display, string unit, string function, string current, bool diode, bool continuity)
        {
            if (diode && continuity) return "Диод + прозвонка";
            if (diode) return "Диод";
            if (continuity) return "Прозвонка";
            if (string.Equals(function?.Trim(), "NCV", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(display, "NCV", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(display, "EF", StringComparison.OrdinalIgnoreCase)) return "Бесконтактная проверка";
            if (string.IsNullOrEmpty(unit) && string.Equals(display, "AUTO", StringComparison.OrdinalIgnoreCase))
                return "Автовыбор измерения";
            switch (BaseUnit(unit))
            {
                case "V": return WithCurrent("Напряжение", current);
                case "A": return WithCurrent("Ток", current);
                case "Ω": return "Сопротивление";
                case "F": return "Ёмкость";
                case "Hz": return "Частота";
                case "%": return "Коэффициент заполнения";
                case "°C":
                case "°F": return "Температура";
                default: return "Неизвестный режим";
            }
        }

        private static string WithCurrent(string mode, string current)
        {
            var direction = (current ?? "").Trim().ToUpperInvariant();
            return direction.Length == 0 ? mode : mode + " " + direction;
        }

        public static string BaseUnit(string unit)
        {
            if (string.IsNullOrEmpty(unit) || unit.Length == 1 || unit == "Hz" ||
                unit[0] == '°') return unit;
            if ("pnumμkMG".IndexOf(unit[0]) >= 0)
            {
                string rest = unit.Substring(1);
                if (rest == "V" || rest == "A" || rest == "Ω" || rest == "F" || rest == "Hz") return rest;
            }
            return unit;
        }

        public bool PlotValue(out double result)
        {
            if (!double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
                || double.IsNaN(result) || double.IsInfinity(result)) return false;
            if (BaseUnit(Unit) == Unit) return true;
            switch (Unit[0])
            {
                case 'p': result *= 1e-12; break;
                case 'n': result *= 1e-9; break;
                case 'u':
                case 'μ': result *= 1e-6; break;
                case 'm': result *= 1e-3; break;
                case 'k': result *= 1e3; break;
                case 'M': result *= 1e6; break;
                case 'G': result *= 1e9; break;
            }
            return !double.IsInfinity(result);
        }
    }

    internal sealed class MeasurementEvent
    {
        public int Schema { get; set; }
        public string Session { get; set; }
        public long Sequence { get; set; }
        public string Utc { get; set; }
        public double? ElapsedMs { get; set; }
        public string Device { get; set; }
        public string DeviceId { get; set; }
        public string Kind { get; set; }
        public string Note { get; set; }
        public string Source { get; set; }
        public Measurement Reading { get; set; }

        [ScriptIgnore]
        public string ModeText => Reading?.Mode ?? "—";
        [ScriptIgnore]
        public string ValueText => Reading == null ? "—" : (Reading.Value + " " + Reading.Unit).Trim();
        [ScriptIgnore]
        public string RangeText => Reading?.RangeText ?? "—";
        [ScriptIgnore]
        public string LocalTime => DateTimeOffset.Parse(Utc, CultureInfo.InvariantCulture).ToLocalTime()
            .ToString("dd.MM.yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture);
        [ScriptIgnore]
        public string Elapsed => ElapsedMs.HasValue
            ? (ElapsedMs.Value / 1000).ToString("F3", CultureInfo.CurrentCulture) : "—";

        [ScriptIgnore]
        public string ResolutionText => Reading?.DisplayResolution == null ? "—" :
            (Reading.DisplayResolution + " " + Reading.Unit).Trim();
        [ScriptIgnore]
        public string FlagsText => Reading?.Flags ?? "—";
    }

    internal sealed class MeasurementHistory
    {
        internal const string Sample = "Изменение";
        internal const string Connected = "Подключение";
        internal const string Disconnected = "Разрыв связи";
        internal const string Marked = "Отметка";
        internal const string Started = "Начало замера";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private readonly object gate = new object();
        private readonly string filePath;
        private readonly string legacyPath;
        private string session;
        private string device;
        private string deviceId;
        private long origin;
        private long sequence;
        private bool connected;
        private Measurement last;
        private string error;
        private long? xperiaCursor;
        private long cursorFileLength = -1;
        private string xperiaSession;
        private double xperiaOffset;
        internal const string XperiaSource = "Wi-Fi · Xperia";
        private string hubSource = XperiaSource;
        internal string HubSource
        {
            get { lock (gate) return hubSource; }
            set { lock (gate) { if (value == hubSource) return; hubSource = value; xperiaCursor = null; cursorFileLength = -1; } }
        }

        internal long XperiaCursor
        {
            get
            {
                lock (gate)
                {
                    if (!xperiaCursor.HasValue) ReloadCursor(File.Exists(filePath) ? new FileInfo(filePath).Length : 0);
                    return xperiaCursor.Value;
                }
            }
        }

        private void ReloadCursor(long length)
        {
            xperiaCursor = ReadFile<MeasurementEvent>(filePath)
                .Where(e => e.Source == HubSource).Select(e => e.Sequence).DefaultIfEmpty(0L).Max();
            cursorFileLength = length;
        }

        internal void ImportXperia(MeasurementEvent row)
        {
            lock (gate)
            {
                if (row.Source != HubSource) return;
                if (row.Sequence <= XperiaCursor) return;
                // Recheck while holding the same exclusive writer handle used for append.
                // A competing import can have advanced the cursor since the HTTP request.
                using (var stream = OpenWriter())
                {
                    if (stream.Length != cursorFileLength) ReloadCursor(stream.Length);
                    if (row.Sequence <= XperiaCursor) return;
                    if (row.Sequence != XperiaCursor + 1) throw new InvalidDataException("Пропуск в журнале Xperia");
                    if (xperiaSession == row.Session && xperiaOffset > 0)
                    {
                        row.Session = session;
                        row.ElapsedMs = Math.Max(0, row.ElapsedMs.Value - xperiaOffset);
                    }
                    WriteRow(stream, row);
                    xperiaCursor = row.Sequence;
                    cursorFileLength = stream.Length;
                }
            }
        }

        internal void XperiaLive(MeasurementEvent row)
        {
            lock (gate)
            {
                if (row == null)
                {
                    if (xperiaSession != null)
                    {
                        connected = false;
                        last = null;
                    }
                    return;
                }
                if (xperiaSession != row.Session)
                {
                    session = xperiaSession = row.Session;
                    xperiaOffset = 0;
                    sequence = 0;
                }
                connected = true;
                device = row.Device;
                deviceId = row.DeviceId;
                last = row.Reading;
                double age = (DateTimeOffset.UtcNow - DateTimeOffset.Parse(row.Utc, CultureInfo.InvariantCulture)).TotalMilliseconds;
                origin = Stopwatch.GetTimestamp() - (long)((row.ElapsedMs.Value + age - xperiaOffset) * Stopwatch.Frequency / 1000);
            }
        }

        public static string ProjectRoot
        {
            get
            {
                var locationFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "history-location.txt");
                return File.Exists(locationFile) ? File.ReadAllText(locationFile).Trim() : null;
            }
        }

        public static string StorageDirectory
        {
            get
            {
                var root = ProjectRoot;
                return string.IsNullOrWhiteSpace(root)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BluetoothDMM", "History")
                    : Path.Combine(root, "logs", "dmm-windows");
            }
        }

        public MeasurementHistory() : this(StorageDirectory, string.IsNullOrWhiteSpace(ProjectRoot) ? null :
            Path.Combine(ProjectRoot, "logs", "dmm-memory")) { }

        internal MeasurementHistory(string directory, string legacyDirectory)
        {
            filePath = Path.Combine(directory, "measurements.jsonl");
            legacyPath = legacyDirectory;
        }

        public string FilePath => filePath;
        public string Error { get { lock (gate) return error; } }
        public bool IsConnected { get { lock (gate) return connected; } }

        public void Connection(bool active, string name, string id)
        {
            lock (gate) SetConnection(active, name, id, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
        }

        private void SetConnection(bool active, string name, string id, DateTimeOffset at, long ticks)
        {
            if (active == connected && (!active || id == deviceId)) return;
            if (active)
            {
                if (xperiaSession != null)
                {
                    xperiaSession = null;
                    xperiaOffset = 0;
                    session = null;
                }
                if (session == null || (deviceId != null && id != deviceId))
                {
                    if (connected) Append(Disconnected, at, ticks, null, null);
                    device = name;
                    deviceId = id;
                    Start(at, ticks, null);
                }
                device = name;
                deviceId = id;
                connected = true;
                Append(Connected, at, ticks, null, null);
            }
            else
            {
                connected = false;
                Append(Disconnected, at, ticks, null, null);
            }
            last = null;
        }

        public void Observe(Measurement reading, DateTimeOffset utc, long ticks, string name, string id)
        {
            lock (gate)
            {
                if (ticks < origin) return;
                // Some Windows BLE devices notify before reporting their connection state.
                if (!connected || deviceId != id) SetConnection(true, name, id, utc, ticks);
                if (reading.Matches(last)) return;
                if (Append(Sample, utc, ticks, reading, null)) last = reading;
            }
        }

        public string NewSession(string title)
        {
            lock (gate)
            {
                var at = DateTimeOffset.UtcNow;
                var ticks = Stopwatch.GetTimestamp();
                var reading = last;
                if (connected && xperiaSession != null)
                    xperiaOffset += (ticks - origin) * 1000.0 / Stopwatch.Frequency;
                Start(at, ticks, title);
                if (connected)
                {
                    Append(Connected, at, ticks, null, null);
                    if (reading != null) Append(Marked, at, ticks, reading, "Значение на момент начала");
                }
                return session;
            }
        }

        public void Mark(string note)
        {
            if (string.IsNullOrWhiteSpace(note)) return;
            lock (gate)
            {
                var at = DateTimeOffset.UtcNow;
                var ticks = Stopwatch.GetTimestamp();
                if (session == null) Start(at, ticks, null);
                Append(Marked, at, ticks, connected ? last : null, note.Trim());
            }
        }

        private void Start(DateTimeOffset utc, long ticks, string title)
        {
            session = Guid.NewGuid().ToString("N");
            origin = ticks;
            sequence = 0;
            last = null;
            Append(Started, utc, ticks, null, title);
        }

        private bool Append(string kind, DateTimeOffset utc, long ticks, Measurement reading, string note)
        {
            try
            {
                var row = new MeasurementEvent
                {
                    Schema = 1, Session = session, Sequence = sequence + 1,
                    Utc = utc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                    ElapsedMs = (ticks - origin) * 1000.0 / Stopwatch.Frequency,
                    Device = device, DeviceId = deviceId, Kind = kind, Note = note, Source = "Bluetooth",
                    Reading = reading
                };
                if (xperiaSession != null) row.Source = "ПК · отметка";
                using (var stream = OpenWriter()) WriteRow(stream, row);
                sequence++;
                error = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                error = ex.Message;
                return false;
            }
        }

        private FileStream OpenWriter()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath));
            return new FileStream(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        }

        private static void WriteRow(FileStream stream, MeasurementEvent row)
        {
            var bytes = Utf8.GetBytes(new JavaScriptSerializer().Serialize(row) + Environment.NewLine);
            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                if (stream.ReadByte() != '\n') stream.WriteByte((byte)'\n');
            }
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }

        public List<MeasurementEvent> Read()
        {
            var rows = ReadFile<MeasurementEvent>(filePath)
                .Where(row => row.Schema == 1 && row.Session != null && ValidTime(row.Utc))
                .ToList();
            if (legacyPath == null) return rows;
            var changes = ReadFile<LegacyRow>(Path.Combine(legacyPath, "changes.jsonl"));
            var marks = ReadFile<LegacyRow>(Path.Combine(legacyPath, "history.jsonl"))
                .Where(row => row.Id > 0 && ValidTime(row.Time)).GroupBy(row => row.Id).Select(group => group.Last());
            // A legacy measurement can appear in both files. Keep the numbered entry and its final note.
            var entries = marks.ToList();
            var recorded = new HashSet<Tuple<string, string, string>>(entries.Select(row => row.Key()));
            var legacy = changes.Where(row => !recorded.Contains(row.Key())).Concat(entries)
                .Where(row => ValidTime(row.Time))
                .OrderBy(row => DateTimeOffset.Parse(row.Time, CultureInfo.InvariantCulture));
            long index = 0;
            foreach (var row in legacy)
            {
                var time = DateTimeOffset.Parse(row.Time, CultureInfo.InvariantCulture);
                rows.Add(new MeasurementEvent
                {
                    Schema = 1, Session = "legacy-" + time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Sequence = ++index, Utc = time.ToUniversalTime().ToString("o"),
                    Kind = row.Id > 0 ? Marked : Sample, Note = row.Note,
                    Source = "Старый журнал · " + row.Source,
                    Reading = Measurement.Create(row.Value, row.Unit, null, null, null, false, false, null, null)
                });
            }
            return rows;
        }

        private static bool ValidTime(string value)
        {
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        }

        private static IEnumerable<T> ReadFile<T>(string path) where T : class
        {
            if (!File.Exists(path)) yield break;
            var serializer = new JavaScriptSerializer();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream, Utf8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    T value;
                    try { value = serializer.Deserialize<T>(line); }
                    catch (ArgumentException) { continue; }
                    catch (InvalidOperationException) { continue; }
                    if (value != null) yield return value;
                }
            }
        }

        private sealed class LegacyRow
        {
            public int Id { get; set; }
            public string Time { get; set; }
            public string Value { get; set; }
            public string Unit { get; set; }
            public string Source { get; set; }
            public string Note { get; set; }
            public Tuple<string, string, string> Key() => Tuple.Create(Time, Value, Unit);
        }
    }
}
