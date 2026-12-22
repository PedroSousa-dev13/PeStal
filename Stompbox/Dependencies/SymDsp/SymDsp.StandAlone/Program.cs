using AudioPlugSharpStandalone;
using SymDsp.Examples;
using SymDsp.AudioPlugSharp;

public class AnalogDelayPlugin : SymDspPlugin<AnalogDelay>
{
}

internal class Program
{
    [STAThread]
    private static void Main()
    {
        StandaloneHost.ForPlugin<AnalogDelayPlugin>().Run();
    }
}