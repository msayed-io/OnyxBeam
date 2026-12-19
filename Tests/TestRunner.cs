using System;

namespace OnyxBeam.UnitTests
{
    internal static class TestRunner
    {
        [STAThread]
        private static int Main()
        {
            return SelfTest.Run(false) == 0 ? 0 : 1;
        }
    }
}
