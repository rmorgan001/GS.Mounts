/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>Builds the server's logger: a daily file kept for 14 days and the in-memory buffer.</summary>
public static class LogSetup
{
    private const string Template =
        "{UtcTime:l}Z [{Level:u3}] {SourceContext:l} {Message:lj}{NewLine}{Exception}";

    /// <summary>Creates the logger. Disposing it flushes the file.</summary>
    public static Logger Create(string directory, LogEventLevel minimumLevel, RingBufferSink buffer) =>
        new LoggerConfiguration()
            .MinimumLevel.Is(minimumLevel)
            .Enrich.With(new UtcTimeEnricher())
            .WriteTo.Sink(buffer)
            .WriteTo.Async(sinks => sinks.File(
                Path.Combine(directory, "gsmounts-.log"),
                outputTemplate: Template,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14))
            .CreateLogger();

    private sealed class UtcTimeEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) =>
            logEvent.AddPropertyIfAbsent(new LogEventProperty("UtcTime", new ScalarValue(
                logEvent.Timestamp.UtcDateTime.ToString(
                    "yyyy-MM-dd HH:mm:ss.ffffff", System.Globalization.CultureInfo.InvariantCulture))));
    }
}
