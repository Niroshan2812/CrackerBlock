using System;
using System.Text.Json;

namespace AppBlocker.Core.IPC
{
    public class IpcRequest
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Command { get; set; } = string.Empty;
        public string? Payload { get; set; }
        public string? SessionToken { get; set; }

        public static IpcRequest Create(string command, object? payload = null, string? sessionToken = null)
        {
            return new IpcRequest
            {
                Command = command,
                Payload = payload != null ? JsonSerializer.Serialize(payload) : null,
                SessionToken = sessionToken
            };
        }

        public T? GetPayload<T>()
        {
            if (string.IsNullOrWhiteSpace(Payload))
            {
                return default;
            }
            return JsonSerializer.Deserialize<T>(Payload);
        }
    }

    public class IpcResponse
    {
        public string RequestId { get; set; } = string.Empty;
        public bool Success { get; set; }
        public string? Message { get; set; }
        public string? Payload { get; set; }

        public static IpcResponse Ok(string requestId, string? message = null, object? payload = null)
        {
            return new IpcResponse
            {
                RequestId = requestId,
                Success = true,
                Message = message ?? "Success",
                Payload = payload != null ? JsonSerializer.Serialize(payload) : null
            };
        }

        public static IpcResponse Error(string requestId, string errorMessage)
        {
            return new IpcResponse
            {
                RequestId = requestId,
                Success = false,
                Message = errorMessage
            };
        }

        public T? GetPayload<T>()
        {
            if (string.IsNullOrWhiteSpace(Payload))
            {
                return default;
            }
            return JsonSerializer.Deserialize<T>(Payload);
        }
    }

    public class ServiceStatusDto
    {
        public bool IsRunning { get; set; } = true;
        public bool IsBlockingPaused { get; set; }
        public int ActiveAppRuleCount { get; set; }
        public int ActiveWebRuleCount { get; set; }
        public DateTime ServiceStartTime { get; set; }
        public string ProcessName { get; set; } = "AppBlocker.Service";
    }

    public class RuleUpdateDto
    {
        public int RuleId { get; set; }
        public string RuleType { get; set; } = "App"; // "App" or "Web"
        public string Target { get; set; } = string.Empty;
        public string? RedirectUrl { get; set; }
        public bool IsActive { get; set; } = true;
        public string ScheduleType { get; set; } = "Always";
    }

    public class PauseBlockingDto
    {
        public int DurationMinutes { get; set; } // 0 for indefinite until resumed
    }

    public class TemporaryUnlockDto
    {
        public string ProcessName { get; set; } = string.Empty;
        public int DurationMinutes { get; set; } = 15;
    }

    public class TaskManagerStateDto
    {
        public bool IsDisabled { get; set; }
    }

    public class BrowserHardeningDto
    {
        public bool DisableIncognito { get; set; } = true;
        public bool DisableDnsOverHttps { get; set; } = true;
        public bool LockFirefoxProxy { get; set; } = true;
    }

    public class WatchdogStatusDto
    {
        public bool IsWatchdogActive { get; set; }
        public int WatchdogPid { get; set; }
        public bool IsCleanShutdownSignaled { get; set; }
    }

    public class StartFocusSessionDto
    {
        public int DurationMinutes { get; set; } = 25;
        public bool IsStrictNuclearMode { get; set; } = false;
        public string SessionName { get; set; } = "Pomodoro Sprint";
    }

    public class FocusSessionStatusDto
    {
        public bool IsActive { get; set; }
        public string SessionName { get; set; } = "Focus Session";
        public int TotalSeconds { get; set; }
        public int RemainingSeconds { get; set; }
        public bool IsStrictNuclearMode { get; set; }
        public DateTime? EndsAt { get; set; }
    }

    public class CustomScheduleDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string StartTime { get; set; } = "09:00";
        public string EndTime { get; set; } = "17:00";
        public string DaysOfWeek { get; set; } = "Mon,Tue,Wed,Thu,Fri";
        public bool IsActive { get; set; } = true;
        public bool IsActiveNow { get; set; }
    }

    public class SafeChildModeDto
    {
        public bool IsEnabled { get; set; }
        public bool BlockAdultSites { get; set; } = true;
        public bool BlockSocialMedia { get; set; } = true;
        public bool BlockGaming { get; set; } = true;
        public bool EnforceSafeSearch { get; set; } = true;
        public bool BlockVpnAndBypass { get; set; } = true;
    }

    public class AuthenticateSessionDto
    {
        public string Pin { get; set; } = string.Empty;
    }

    public class AuthSessionResponseDto
    {
        public string SessionToken { get; set; } = string.Empty;
        public DateTime ExpiresAtUtc { get; set; }
    }
}
