namespace Pcus.Services;

// The real AppInfo lives in SystemIntegration.cs (Windows-only code); the test only needs the version string.
public static class AppInfo
{
    public static string Version => "test";
}
