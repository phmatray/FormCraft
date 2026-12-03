#!/usr/bin/env dotnet
#:package Isotope
#:package Isotope.DotNet
#:include build/BuildVersioning.cs
// FormCraft's build: `dotnet run build.cs` lists the targets, `dotnet run build.cs -- test` runs one.
// CI runs format, test and pack; the release job runs publish. See build/README.md.
using System.Xml.Linq;
using FormCraft.Build;
using Isotope;

return await new FormCraftBuild(args).Run();

partial class FormCraftBuild(string[] args) : IsotopeBuild(args)
{
    const string Solution = "FormCraft.sln";
    const string Artifacts = "artifacts";
    const string TestResults = "test-results"; // the directory every workflow uploads

    // What each suite must write. The run below asks for these and then checks they exist: a runner
    // that stops writing one would otherwise leave the build green with half its reports gone (#276).
    static readonly string[] ReportKinds = ["*.trx", "*.html"];

    string Configuration => Option("Release"); // --configuration

    [Target]
    Cmd Restore() => DotNet.Restore(Solution);

    // MinVer sets every version from the git tag, so none is passed here.
    [Target, After(nameof(Restore))]
    Cmd Compile() => DotNet.Build(Solution, Configuration, noRestore: true);

    // The only thing that reads .editorconfig (#301). Not a dependency of Test: style is checked in CI,
    // and a missing brace must not stop someone from running the tests.
    [Target, After(nameof(Restore))]
    Cmd Format() => new("dotnet", "format", Solution, "--verify-no-changes", "--no-restore");

    [Target, After(nameof(Compile))]
    async Task<Step> Test(CancellationToken ct)
    {
        var suites = FindSuites();
        if (suites.Count == 0)
            return new CheckFailed("No project sets UseMicrosoftTestingPlatformRunner, so no test would run");

        // Emptied once the run is sure to happen: report names carry a timestamp, so an old red run's
        // reports would stay next to a green one's.
        if (Directory.Exists(TestResults))
            Directory.Delete(TestResults, recursive: true);

        // Every suite runs before any failure is reported, so one red run names them all.
        var problems = new List<string>();
        foreach (var suite in suites)
        {
            var run = await Sh.Run(DotNet.Test(suite.Project, Configuration, noBuild: true, extra:
            [
                "-f", suite.Framework,
                "--",
                "--results-directory", Path.GetFullPath(ResultsFor(suite)),
                "--report-xunit-trx",
                "--report-xunit-html",
            ]), ct);

            if (run is Cancelled)
                return run;

            // A suite that did not complete owes no report: its own line already says what happened.
            if (run is not Ok)
                problems.Add($"{suite.Name} {suite.Framework} did not complete (reports, if any, in {ResultsFor(suite)})");
            else if (MissingReports(suite) is { Length: > 0 } missing)
                problems.Add($"{suite.Name} {suite.Framework} wrote no {string.Join(", ", missing)} in {ResultsFor(suite)}");
        }

        return problems.Count == 0 ? new Ok() : new CheckFailed(string.Join("; ", problems));
    }

    // Each package is named: a new adapter ships only once it is added here.
    [Target, After(nameof(Test))]
    Cmd[] Pack()
    {
        if (Directory.Exists(Artifacts))
            Directory.Delete(Artifacts, recursive: true); // publish sends every package in it
        return [PackOne("FormCraft"), PackOne("FormCraft.ForMudBlazor"), PackOne("FormCraft.ForFluentUI")];
    }

    // Only the release job runs this, on the tag release-please made. It fails rather than skips: a
    // release that published nothing must not be green (#226). --skip-duplicate makes a re-run safe.
    // `dotnet nuget push` reads the key from NUGET_API_KEY and sends each .snupkg with its .nupkg.
    [Target, After(nameof(Pack))]
    async Task<Step> Publish(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NUGET_API_KEY")))
            return new CheckFailed("NUGET_API_KEY is not set");

        var tags = new StringWriter();
        var git = await Sh.Run("git", ["tag", "--points-at", "HEAD"], ct, output: tags);
        if (git is not Ok)
            return git;
        if (!tags.ToString().Split('\n').Any(BuildVersioning.IsVersionTag))
            return new CheckFailed("HEAD carries no version tag, so there is no release to publish");

        return await Sh.Run(DotNet.NuGetPush($"{Artifacts}/*.nupkg", "https://api.nuget.org/v3/index.json", skipDuplicate: true), ct);
    }

    Cmd PackOne(string project) => DotNet.Pack(project, Configuration, noBuild: true, output: Artifacts);

    // One directory per suite and framework, so a report's path says where it came from (#256).
    static string ResultsFor(Suite suite) => Path.Combine(TestResults, suite.Name, suite.Framework);

    static string[] MissingReports(Suite suite) =>
        [.. ReportKinds.Where(kind => !Directory.Exists(ResultsFor(suite)) || Directory.GetFiles(ResultsFor(suite), kind).Length == 0)];

    // Found by the property that makes a project a test application, never by its name: a suite called
    // FormCraft.E2E must not be left out in silence. One entry per framework the project targets.
    static List<Suite> FindSuites() =>
    [
        .. from directory in Directory.GetDirectories(".").Order(StringComparer.Ordinal)
           from path in Directory.GetFiles(directory, "*.csproj")
           let project = XDocument.Load(path)
           where (string?)project.Descendants("UseMicrosoftTestingPlatformRunner").FirstOrDefault() == "true"
           from framework in (project.Descendants("TargetFrameworks").FirstOrDefault() ?? project.Descendants("TargetFramework").First()).Value.Split(';')
           select new Suite(path, Path.GetFileNameWithoutExtension(path), framework),
    ];

    sealed record Suite(string Project, string Name, string Framework);
}
