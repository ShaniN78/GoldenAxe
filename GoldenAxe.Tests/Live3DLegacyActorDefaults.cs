using NUnit.Framework;

namespace GoldenAxe.Tests;

/// <summary>
/// Existing Live 3D actor tests inspect a transparent overlay. Keep the Stage 1
/// full-3D world off unless a Stage 1 environment test turns it back on.
/// </summary>
[SetUpFixture]
public sealed class Live3DLegacyActorDefaults
{
    [OneTimeSetUp]
    public void KeepLegacyLive3DTestsOnActorOverlay()
    {
        Stage1Environment3D.Enabled = false;
        CampEnvironment3D.Enabled = false;
        Stage2Environment3D.Enabled = false;
        Stage3Environment3D.Enabled = false;
    }
}
