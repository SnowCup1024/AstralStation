using System.Diagnostics;

// A simulated launcher can only start another copy of itself.
using var child = args is ["launcher"] ? Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
{
    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
}) : null;
try { await Task.WhenAny(Task.Run(Console.ReadLine), Task.Delay(TimeSpan.FromSeconds(45))); }
finally
{
    if (child != null)
    {
        child.StandardInput.Close();
        await child.WaitForExitAsync();
    }
}
