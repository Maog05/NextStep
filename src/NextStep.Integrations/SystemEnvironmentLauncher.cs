using System.Diagnostics;
using NextStep.BLL;

namespace NextStep.Integrations;

public sealed class SystemEnvironmentLauncher : IEnvironmentLauncher
{
    public List<object> Prepare(List<Dictionary<string, object?>> resources)
    {
        var results = new List<object>();
        var platform = OperatingSystem.IsWindows() ? "windows" : "linux";
        foreach (var resource in resources)
        {
            if (resource["platform"]?.ToString() is string resourcePlatform &&
                resourcePlatform != "any" && resourcePlatform != platform) continue;
            var type = resource["type"]?.ToString();
            var target = resource["target"]?.ToString() ?? "";
            try
            {
                if (type is "page" or "repository" &&
                    Uri.TryCreate(target, UriKind.Absolute, out var url))
                {
                    if (url.Scheme is not ("http" or "https")) throw new ArgumentException("Solo se permiten URL HTTP o HTTPS.");
                    Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                }
                else
                {
                    if (!Path.IsPathFullyQualified(target) ||
                        (!Directory.Exists(target) && !File.Exists(target)))
                        throw new ArgumentException("La ruta local no existe o no es absoluta.");
                    if (type == "editor")
                    {
                        var editor = Environment.GetEnvironmentVariable("NEXTSTEP_EDITOR") ?? "code";
                        var start = new ProcessStartInfo(editor) { UseShellExecute = false };
                        start.ArgumentList.Add(target);
                        Process.Start(start);
                    }
                    else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                }
                results.Add(new { id = resource["id"], success = true, message = "Abierto" });
            }
            catch (Exception error)
            {
                results.Add(new { id = resource["id"], success = false, message = error.Message });
            }
        }
        return results;
    }
}
