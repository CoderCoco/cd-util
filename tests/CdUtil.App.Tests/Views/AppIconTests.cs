using System.IO;
using System.Runtime.InteropServices;
using CdUtil.App.Views;

namespace CdUtil.App.Tests.Views;

public sealed class AppIconTests
{
    // @spec UI-249
    [Fact]
    public void The_program_file_carries_an_icon()
    {
        var program = Path.ChangeExtension(typeof(MainWindow).Assembly.Location, ".exe");

        Assert.True(File.Exists(program), program);
        // An index of -1 asks only how many icons the file holds.
        Assert.Equal(1u, ExtractIconEx(program, -1, IntPtr.Zero, IntPtr.Zero, 0));
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr large, IntPtr small, uint count);
}
