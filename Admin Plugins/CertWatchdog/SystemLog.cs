using System.Collections.Generic;
using System.Reflection;
using CommunitySDK;
using VideoOS.Platform;
using VideoOS.Platform.Admin;
using VideoOS.Platform.Log;

namespace CertWatchdog
{
    internal class SystemLog : SystemLogBase
    {
        public SystemLog(PluginLog log) : base("CertWatchdog", log) { }

        // LogMessage.CategoryName only exists from MIP SDK 2025 R3. Set it through
        // reflection so the plugin still loads on older XProtect versions (same as Auditor).
        private static readonly PropertyInfo _categoryNameProp =
            typeof(LogMessage).GetProperty("CategoryName");

        protected override Dictionary<string, LogMessage> BuildMessages()
        {
            var messages = CreateMessages();
            foreach (var msg in messages.Values)
                _categoryNameProp?.SetValue(msg, "Certificate Monitoring");
            return messages;
        }

        private static Dictionary<string, LogMessage> CreateMessages() => new Dictionary<string, LogMessage>
        {
            ["CertExpiring"] = new LogMessage
            {
                Id = "CertExpiring",
                Group = Group.System,
                Severity = Severity.Warning,
                Status = Status.Failure,
                RelatedObjectKind = Kind.Server,
                Category = Category.VideoOut.ToString(),
                Message = "Certificate for '{p1}' expires in {p2} days"
            },
            ["CertCheckComplete"] = new LogMessage
            {
                Id = "CertCheckComplete",
                Group = Group.System,
                Severity = Severity.Info,
                Status = Status.Success,
                RelatedObjectKind = Kind.Server,
                Category = Category.VideoOut.ToString(),
                Message = "Certificate check complete: {p1} endpoints checked, {p2} expiring"
            },
            ["CertCheckError"] = new LogMessage
            {
                Id = "CertCheckError",
                Group = Group.System,
                Severity = Severity.Error,
                Status = Status.Failure,
                RelatedObjectKind = Kind.Server,
                Category = Category.VideoOut.ToString(),
                Message = "Certificate check failed for '{p1}': {p2}"
            }
        };

        public void CertExpiring(string endpoint, int daysLeft) =>
            WriteEntry("CertExpiring", new Dictionary<string, string> { ["p1"] = endpoint, ["p2"] = daysLeft.ToString() });

        public void CertCheckComplete(int totalChecked, int expiringCount) =>
            WriteEntry("CertCheckComplete", new Dictionary<string, string> { ["p1"] = totalChecked.ToString(), ["p2"] = expiringCount.ToString() });

        public void CertCheckError(string endpoint, string error) =>
            WriteEntry("CertCheckError", new Dictionary<string, string> { ["p1"] = endpoint, ["p2"] = error });
    }
}
