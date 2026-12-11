using System;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>Abstraction over the system clock so timestamps are testable.</summary>
    public interface IClock
    {
        DateTime Now { get; }
        DateTime UtcNow { get; }
        DateTimeOffset UtcNowOffset { get; }
    }

    public sealed class SystemClock : IClock
    {
        public static SystemClock Instance { get; } = new();

        public DateTime Now => DateTime.Now;
        public DateTime UtcNow => DateTime.UtcNow;
        public DateTimeOffset UtcNowOffset => DateTimeOffset.UtcNow;
    }
}
