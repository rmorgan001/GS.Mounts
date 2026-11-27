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
using GS.Mounts.Abstractions.Monitoring;
using Microsoft.Extensions.Logging;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>Brings standard .NET log messages, including the web server's, into the monitor.</summary>
public sealed class MonitorLoggerProvider(IMonitor monitor) : ILoggerProvider
{
    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new Logger(monitor, categoryName);

    /// <inheritdoc />
    public void Dispose()
    {
        // The monitor belongs to its creator.
    }

    private sealed class Logger(IMonitor monitor, string category) : ILogger
    {
        private readonly MonitorDevice _device =
            category.StartsWith("GS.Mounts.WebUI", StringComparison.Ordinal) ? MonitorDevice.Ui : MonitorDevice.Server;
        private readonly string _source = category[(category.LastIndexOf('.') + 1)..];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && monitor.Wants(_device, MonitorCategory.Server, TypeOf(logLevel));

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var message = formatter(state, exception);
            if (exception is not null) message += " " + exception;
            monitor.Log(_device, MonitorCategory.Server, TypeOf(logLevel), 0, message, _source);
        }

        private static MonitorType TypeOf(LogLevel level) => level switch
        {
            LogLevel.Trace or LogLevel.Debug => MonitorType.Debug,
            LogLevel.Information => MonitorType.Information,
            LogLevel.Warning => MonitorType.Warning,
            _ => MonitorType.Error
        };
    }
}
