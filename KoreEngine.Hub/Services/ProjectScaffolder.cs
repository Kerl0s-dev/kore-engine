using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;

namespace KoreEngine.Hub.Services;

/// <summary>
/// Crée un projet de jeu. Un projet ne contient plus ni éditeur, ni Player, ni copie du moteur :
/// seulement ses contenus (Assets/, Packages/), sa disposition de fenêtres (imgui.ini) et un
/// projet Scripts (.Scripts.csproj + .sln) qui sert à éditer les scripts dans Visual Studio.
/// L'éditeur, partagé par tous les projets, est lancé avec le chemin du projet (voir EditorLauncher).
/// </summary>
public static class ProjectScaffolder
{
    public static void Create(EngineLayout engine, string targetDir, string projectName, Action<string>? onLog = null)
    {
        void Log(string msg) => onLog?.Invoke(msg);

        string projectPath = Path.Combine(targetDir, projectName);

        if (Directory.Exists(projectPath) && Directory.GetFileSystemEntries(projectPath).Length > 0)
            throw new Exception($"The target folder is not empty : {projectPath}");

        Directory.CreateDirectory(projectPath);
        Log($"[ProjectScaffolder] Creation of the project '{projectName}' in {targetDir}");

        Directory.CreateDirectory(Path.Combine(projectPath, "Assets"));
        WriteScriptsCsproj(projectPath, projectName, engine.RuntimeDll, Log);
        WriteSln(projectPath, projectName, Log);
        WriteGitIgnore(projectPath, Log);
        WriteImGui(engine.TemplatesDir, projectPath, Log);
        WritePackages(engine.TemplatesDir, projectPath, Log);

        Log("[ProjectScaffolder] Project created successfully.");
    }

    /// <summary>
    /// Appelé à chaque ouverture : le moteur a pu être déplacé ou mis à jour, on repointe donc le
    /// .Scripts.csproj vers le KoreEngine.Runtime.dll courant (IntelliSense des scripts dans Visual Studio).
    /// Un projet créé avant l'éditeur unique est ainsi migré sans rien casser.
    /// </summary>
    public static void SyncScriptsProject(string projectPath, string projectName, string runtimeDll, Action<string>? onLog = null)
    {
        string csproj = Path.Combine(projectPath, $"{projectName}.Scripts.csproj");

        if (!File.Exists(csproj))
        {
            WriteScriptsCsproj(projectPath, projectName, runtimeDll, line => onLog?.Invoke(line));
            return;
        }

        string text = File.ReadAllText(csproj);
        string escaped = SecurityElement.Escape(runtimeDll) ?? runtimeDll;

        string updated = Regex.Replace(
            text,
            @"(<Reference\s+Include=""KoreEngine\.Core""\s*>\s*<HintPath>)[^<]*(</HintPath>)",
            m => m.Groups[1].Value + escaped + m.Groups[2].Value,
            RegexOptions.Singleline);

        if (updated != text)
        {
            File.WriteAllText(csproj, updated);
            onLog?.Invoke($"[ProjectScaffolder] Reference to KoreEngine.Core updated : {runtimeDll}");
        }
    }

    static void WriteScriptsCsproj(string targetDir, string projectName, string runtimeDll, Action<string> log)
    {
        string content =
$@"<Project Sdk=""Microsoft.NET.Sdk"">

	<PropertyGroup>
		<OutputType>Library</OutputType>
		<TargetFramework>net10.0</TargetFramework>
		<ImplicitUsings>enable</ImplicitUsings>
		<Nullable>disable</Nullable>
		<AllowUnsafeBlocks>true</AllowUnsafeBlocks>
		<EnableDefaultCompileItems>false</EnableDefaultCompileItems>
	</PropertyGroup>

	<ItemGroup>
		<Compile Include=""Assets/**/*.cs"" />
	</ItemGroup>

    <PropertyGroup>
        <DefineConstants>$(DefineConstants);KORE_ENGINE_EDITOR</DefineConstants>
    </PropertyGroup>

	<ItemGroup>
		<PackageReference Include=""SDL3-CS"" Version=""3.4.10.2"" />
	</ItemGroup>

	<ItemGroup>
		<Reference Include=""KoreEngine.Core"">
			<HintPath>{SecurityElement.Escape(runtimeDll)}</HintPath>
			<Private>False</Private>
		</Reference>
	</ItemGroup>
</Project>
";
        File.WriteAllText(Path.Combine(targetDir, $"{projectName}.Scripts.csproj"), content);
        log($"[ProjectScaffolder] File 'Scripts.csproj' written : {targetDir}{Path.DirectorySeparatorChar}{projectName}.Scripts.csproj");
    }

    // Solution Visual Studio : contient uniquement le projet Scripts
    static void WriteSln(string targetDir, string projectName, Action<string> log)
    {
        string scriptsGuid = Guid.NewGuid().ToString("B").ToUpper();
        string typeGuid = "{9A19103F-16F7-4668-BE54-9A1E7A4F7556}";

        string content = $@"Microsoft Visual Studio Solution File, Format Version 12.00
# Visual Studio Version 17
VisualStudioVersion = 17.0.31903.59
MinimumVisualStudioVersion = 10.0.40219.1
Project(""{typeGuid}"") = ""{projectName}.Scripts"", ""{projectName}.Scripts.csproj"", ""{scriptsGuid}""
EndProject
Global
	GlobalSection(SolutionConfigurationPlatforms) = preSolution
		Release|Any CPU = Release|Any CPU
	EndGlobalSection
	GlobalSection(ProjectConfigurationPlatforms) = postSolution
		{scriptsGuid}.Release|Any CPU.ActiveCfg = Release|Any CPU
		{scriptsGuid}.Release|Any CPU.Build.0 = Release|Any CPU
	EndGlobalSection
	GlobalSection(SolutionProperties) = preSolution
		HideSolutionNode = FALSE
	EndGlobalSection
EndGlobal";

        File.WriteAllText(Path.Combine(targetDir, $"{projectName}.sln"), content);
        log($"[ProjectScaffolder] File '.sln' written : {targetDir}{Path.DirectorySeparatorChar}{projectName}.sln");
    }

    // Library/ (scripts compilés par l'éditeur) et Build/ (jeu exporté) sont générés : on ne les versionne pas
    static void WriteGitIgnore(string targetDir, Action<string> log)
    {
        File.WriteAllText(Path.Combine(targetDir, ".gitignore"), "Library/\nBuild/\nbin/\nobj/\n.vs/\n*.user\n");
        log("[ProjectScaffolder] File '.gitignore' written.");
    }

    // Disposition de fenêtres par défaut : l'éditeur l'enregistre ensuite à la racine du projet
    static void WriteImGui(string templatesDir, string targetDir, Action<string> log)
    {
        string source = Path.Combine(templatesDir, "imgui.ini");
        string destination = Path.Combine(targetDir, "imgui.ini");

        if (File.Exists(source))
        {
            File.Copy(source, destination, overwrite: true);
            log($"[ProjectScaffolder] File 'imgui.ini' written : {destination}");
        }
        else
        {
            log($"[ProjectScaffolder] WARNING : imgui.ini not found in {templatesDir}");
        }
    }

    static void WritePackages(string templatesDir, string targetDir, Action<string> log)
    {
        string source = Path.Combine(templatesDir, "Packages");
        string destination = Path.Combine(targetDir, "Packages");

        // Le dossier existe toujours dans le projet, même si la source est absente
        Directory.CreateDirectory(destination);

        if (!Directory.Exists(source))
        {
            log($"[ProjectScaffolder] WARNING : Packages folder not found : {source}");
            return;
        }

        CopyDirectory(source, destination);
        log($"[ProjectScaffolder] Packages folder copied : {destination}");
    }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);

        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }

    // Resolve the engine binaries from Release when available (the normal
    // distribution/publish configuration), while keeping Release as a fallback
    // for development builds. Generated projects still use their own Release
    // output directory, so this only changes where engine binaries are read from.
    public static string ResolveEngineOutputDir(string engineDir, string projectName)
    {
        string projectDir = Path.Combine(engineDir, projectName);
        string binDir = Path.Combine(projectDir, "bin");

        // dotnet can place outputs in many valid layouts, for example:
        //   bin/Release/net10.0/
        //   bin/Release/net10.0/linux-x64/
        //   bin/Release/net10.0/linux-x64/publish/
        // and the equivalent Windows/RID layouts. Do not assume one of them.
        if (!Directory.Exists(binDir))
            return Path.Combine(binDir, "Release", "net10.0");

        string dllName = projectName + ".dll";
        var candidates = Directory.GetFiles(binDir, dllName, SearchOption.AllDirectories)
            .Select(path => new { Path = path, Score = ScoreEngineOutput(path) })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => File.GetLastWriteTimeUtc(x.Path))
            .Select(x => Path.GetDirectoryName(x.Path)!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return candidates.Count > 0
            ? candidates[0]
            : Path.Combine(binDir, "Release", "net10.0");
    }

    static int ScoreEngineOutput(string dllPath)
    {
        string normalized = dllPath.Replace('\\', '/');
        string lower = normalized.ToLowerInvariant();
        int score = 0;

        // Prefer the current runtime identifier when a RID-specific build exists.
        string? rid = CurrentNativeRid();
        if (rid != null && lower.Contains("/" + rid + "/")) score += 1000;

        // A publish directory is the most complete output (native files included).
        if (lower.EndsWith("/publish/" + Path.GetFileName(dllPath).ToLowerInvariant())) score += 500;
        if (lower.Contains("/publish/")) score += 400;

        // Prefer Release over Release, but both are valid.
        if (lower.Contains("/release/")) score += 200;
        if (lower.Contains("/Release/")) score += 100;

        // Prefer the requested target framework, while still allowing any TFM
        // dotnet actually generated if the project changes in the future.
        if (lower.Contains("/net10.0/")) score += 50;

        return score;
    }

    static string? CurrentNativeRid()
    {
        string arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => ""
        };
        if (arch.Length == 0) return null;

        if (OperatingSystem.IsWindows()) return $"win-{arch}";
        if (OperatingSystem.IsLinux()) return $"linux-{arch}";
        if (OperatingSystem.IsMacOS()) return $"osx-{arch}";
        return null;
    }
}
