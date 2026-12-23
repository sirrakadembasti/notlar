using System.IO;
using System.Runtime.CompilerServices;
using Notum.App.Services;

namespace Notum.Tests;

internal static class TestLogFolder
{
    [ModuleInitializer]
    internal static void Redirect() => AppLogger.LogDir = Path.Combine(Path.GetTempPath(), "notum_test_logs");
}
