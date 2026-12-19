using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace EventMessenger.Connector
{
    public enum SmartAppControlState
    {
        /// <summary>the value does not exist: an older Windows, Windows Server, or a Windows without the feature</summary>
        NotPresent,

        Off,

        /// <summary>enforcing: unsigned programs that Microsoft does not know are blocked</summary>
        On,

        /// <summary>learning: nothing is blocked yet, but it may turn to enforcing</summary>
        Evaluation,

        /// <summary>a value this program does not know</summary>
        Unknown
    }

    /// <summary>
    /// Whether Windows' Smart App Control is active. It has no exception list: a program it does not know and that is not signed by a
    /// trusted publisher cannot run, so the connector (event_cmd.exe, copied out of the package, unsigned) is blocked while it is on.
    /// </summary>
    public static class SmartAppControl
    {
        public const string KeyPath = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\CI\Policy";
        public const string ValueName = "VerifiedAndReputablePolicyState";

        /// <summary>The meaning of the registry value (0 off, 1 enforcing, 2 evaluation; no value = not present).</summary>
        public static SmartAppControlState Parse(object? value)
        {
            return value switch
            {
                null => SmartAppControlState.NotPresent,
                0 => SmartAppControlState.Off,
                1 => SmartAppControlState.On,
                2 => SmartAppControlState.Evaluation,
                _ => SmartAppControlState.Unknown
            };
        }

        /// <summary>The state on this computer. Readable without administrator rights.</summary>
        [SupportedOSPlatform("windows")]
        public static SmartAppControlState Read()
        {
            try
            {
                return Parse(Registry.GetValue(KeyPath, ValueName, null));
            }
            catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
            {
                return SmartAppControlState.Unknown;
            }
        }

        /// <summary>Whether programs can be blocked now or later (enforcing, or evaluating towards it).</summary>
        public static bool IsActive(SmartAppControlState state)
        {
            return state == SmartAppControlState.On || state == SmartAppControlState.Evaluation;
        }
    }
}
