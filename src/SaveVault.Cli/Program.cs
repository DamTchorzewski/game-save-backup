namespace SaveVault.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        Console.WriteLine("savevault");
        return args.Length == 0 ? 0 : 1;
    }
}
