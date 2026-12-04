using System.Windows;

namespace ErosionBake.Gui;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length is 1 or 2 && args[0] == "--self-test")
            {
                GuiTests.Run(args.Length == 2 ? args[1] : null);
                return 0;
            }
            return new Application().Run(new MainWindow());
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            if (args.Length == 0) MessageBox.Show(e.Message, "Erosion Bake", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
