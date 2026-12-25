using System.IO;
using NUnit.Framework;

namespace GoldenAxe.Tests;

internal static class TestArtifacts
{
    // Two showcases produce a sheet with the same name. Keep their output and intermediate crops separate.
    public static string Output(string fileName, string subfolder = null)
    {
        var context = TestContext.CurrentContext;
        var folder = Path.Combine(context.WorkDirectory, "artifacts", context.Test.MethodName);
        if (subfolder != null)
            folder = Path.Combine(folder, subfolder);
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, fileName);
    }
}
