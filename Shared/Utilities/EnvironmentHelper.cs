using Monitaris.Shared.Enums;

namespace Monitaris.Shared.Utilities;

// TODO: Make instanced and put behind interface.
public static class EnvironmentHelper
{

    public static string DesktopExecutableFileName
    {
        get
        {
            switch (Platform)
            {
                case Platform.Windows:
                    return "Monitaris_Desktop.exe";
                case Platform.Linux:
                case Platform.MacOS:
                    return "Monitaris_Desktop";
                default:
                    throw new PlatformNotSupportedException();
            }
        }
    }

    public static bool IsDebug
    {
        get
        {
#if DEBUG
            return true;
#else
            return false;
#endif
}
}

    public static bool IsLinux => OperatingSystem.IsLinux();

    public static bool IsMac => OperatingSystem.IsMacOS();

    public static bool IsWindows => OperatingSystem.IsWindows();

    public static Platform Platform
    {
        get
        {
            if (IsWindows)
            {
                return Platform.Windows;
            }
            else if (IsLinux)
            {
                return Platform.Linux;
            }
            else if (IsMac)
            {
                return Platform.MacOS;
            }
            else
            {
                return Platform.Unknown;
            }
        }
    }
}
