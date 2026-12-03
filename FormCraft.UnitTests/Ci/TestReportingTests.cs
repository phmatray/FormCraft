using System.Text.RegularExpressions;

namespace FormCraft.UnitTests.Ci;

/// <summary>
/// Guards the build's test-reporting contract (#231). Every claim here was inert before that issue:
/// the build asked for a results directory and two loggers through VSTest's options, and
/// Microsoft.Testing.Platform ignored both (warning <c>MTP0001</c>). So <c>test-results/</c> was never
/// created and no trx or html report was ever produced.
/// </summary>
/// <remarks>
/// <para>
/// Nothing about that failure was visible: it broke no build and reddened no run — the wiring simply
/// *read* correct and produced nothing, which is why it survived several CI reworks (#200, #225,
/// #230). A regression here would be equally quiet, so it is asserted on the build script's text
/// rather than left to be noticed.
/// </para>
/// <para>
/// The workflow assertions are scoped to the <b>job</b> that runs the build (#255), not to the file.
/// Each job gets a fresh workspace, so a build in one job and an upload in another uploads nothing
/// at all — silently, since <c>if-no-files-found: ignore</c> is pinned on every upload. Job splitting
/// is done by indentation in <see cref="WorkflowSource.JobsOf" /> rather than with a YAML parser this
/// project deliberately takes no dependency on.
/// </para>
/// </remarks>
public class TestReportingTests
{
    private static readonly IReadOnlyList<TestRunningJob> TestRunningJobs = DiscoverJobsThatRunTests();

    /// <summary>
    /// The one step name all three workflows use for this upload. Asserted as a literal because it
    /// is also how a human finds the step in a run's log.
    /// </summary>
    private const string UploadStepName = "Publish: test-results";

    /// <summary>
    /// Every build target that reaches <c>test</c>: <c>pack</c> and <c>publish</c> run the suite too.
    /// A workflow invoking any of them owes the artifact.
    /// </summary>
    private const string TargetsThatRunTests = "test|pack|publish";

    /// <summary>
    /// Maps an artifact extension to the runner option that has to be present for the build to
    /// actually emit it. Deliberately lists every reporter xunit.v3's Microsoft.Testing.Platform
    /// runner offers, not only the two in use, so switching format stays a one-line change here
    /// rather than a puzzle: the point of the table is to reject an extension backed by *nothing*.
    /// </summary>
    private static readonly Dictionary<string, string> ReporterForExtension = new(StringComparer.Ordinal)
    {
        ["trx"] = "--report-xunit-trx",
        ["html"] = "--report-xunit-html",
        ["xunit"] = "--report-xunit",
        ["junit"] = "--report-junit",
        ["nunit"] = "--report-nunit",
        ["ctrf"] = "--report-ctrf",
        // No "log" entry any more (#371). The per-assembly .log was written by the VSTest bridge
        // `dotnet test` used under Microsoft.Testing.Platform 1.x; the SDK's native MTP mode writes
        // none, so --results-directory no longer backs a .log and a promised *.log must read as
        // unbacked. (MTP's opt-in --diagnostic log is log_<timestamp>.diag, a different file.)
    };

    /// <summary>
    /// The invocation that means a job runs the suite. Matched anywhere in the job's comment-stripped
    /// text rather than on a <c>run:</c> prefix: a <c>run: |</c> block puts the command on a later
    /// line.
    /// </summary>
    private static string InvocationPattern => $@"dotnet run build\.cs --[^\n]*\b({TargetsThatRunTests})\b";

    /// <summary>One job of one workflow — the scope every workflow claim below is held against.</summary>
    private sealed record TestRunningJob(string Workflow, string Job, string Text)
    {
        /// <summary>Names the offending pair when Shouldly prints the collection on failure.</summary>
        public override string ToString() => $"{Workflow} / {Job}";
    }

    /// <summary>
    /// Every (workflow, job) pair that reaches the build's <c>test</c> target, discovered rather than
    /// listed, so a workflow — or a job — added later is held to the same contract on the day it
    /// lands, which is the failure mode this guard is about: <c>release-please.yml</c> was left
    /// behind by #225 and nobody noticed.
    /// </summary>
    /// <remarks>
    /// Scoped to the <b>job</b> rather than the file (#255). Every job gets a fresh workspace, so a
    /// build in job A leaves nothing for an upload in job B to find — and with
    /// <c>if-no-files-found: ignore</c> pinned on every upload (#252), that combination uploads
    /// nothing while satisfying a file-scoped assertion completely silently. Files are narrowed
    /// first only as a cheap pre-filter: a job that matches implies a file that matches, so it
    /// cannot drop a pair.
    /// </remarks>
    private static IReadOnlyList<TestRunningJob> DiscoverJobsThatRunTests() =>
        WorkflowSource
            .Matching(InvocationPattern)
            .SelectMany(workflow => WorkflowSource
                .JobsOf(workflow)
                .OrderBy(job => job.Key, StringComparer.Ordinal)
                .Where(job => Regex.IsMatch(job.Value, InvocationPattern))
                .Select(job => new TestRunningJob(workflow, job.Key, job.Value)))
            .ToList();

    private static IReadOnlyList<TestRunningJob> JobsThatRunTests()
    {
        // The vacuity guard lives here rather than in one caller: every assertion below is of the
        // form "no job in this set offends", which an empty set satisfies trivially. A rename, a
        // reformatted invocation or a switch to .yaml would empty it and turn the whole class green
        // while checking nothing.
        //
        // It is deliberately only half the protection — it fires when the set is *entirely* empty,
        // and cannot see one workflow dropping out. That case is covered by the test below.
        TestRunningJobs.ShouldNotBeEmpty(
            $"no job invokes dotnet run build.cs -- ({TargetsThatRunTests}) — every assertion over this set would pass vacuously");

        return TestRunningJobs;
    }

    [Fact]
    public void Every_Workflow_That_Runs_Tests_Should_Contribute_A_Job()
    {
        // Job scoping is strictly stronger than the file scoping it replaced — except in one way,
        // which this closes. File scoping could not lose a workflow: the file either matched or it
        // did not. Job scoping can, because a file that matches still contributes nothing when
        // JobsOf fails to split it (an unrecognised `jobs:` layout, a quoted or differently indented
        // job key). The whole-set vacuity guard cannot see that — the set is still non-empty from
        // the other workflows — so the assertions would simply stop covering that file, green.
        //
        // Asserted as an equality against the file-level discovery, which is the one thing known to
        // be complete: every workflow whose text invokes the build must appear in the pair set.
        var covered = JobsThatRunTests()
            .Select(j => j.Workflow)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        covered.ShouldBe(WorkflowSource.Matching(InvocationPattern));
    }

    /// <summary>
    /// Whether the build script enables <paramref name="option" /> itself, as opposed to merely
    /// mentioning a longer option that starts with it. Load-bearing: these option names are prefixes
    /// of one another — <c>--report-xunit</c> of <c>--report-xunit-trx</c>, and
    /// <c>--report-xunit-html</c> of <c>--report-xunit-html-filename</c>, which names a file without
    /// enabling the reporter. A plain substring test would call an extension "backed" by an option
    /// that emits nothing, which is precisely the defect class this file exists to catch.
    /// </summary>
    private static bool Enables(string build, string option) =>
        Regex.IsMatch(build, Regex.Escape(option) + "(?![-A-Za-z])");

    /// <summary>
    /// Whether <paramref name="extension" /> is written by one of xunit.v3's <c>--report-*</c>
    /// reporters, as opposed to merely having some backing option.
    /// </summary>
    /// <remarks>
    /// The distinction was drawn for the VSTest bridge's per-assembly <c>.log</c>, which was backed
    /// by <c>--results-directory</c> rather than by a reporter (#276). Native MTP mode writes no such
    /// file (#371), but the check stays: "backed by an option" is still not "backed by a reporter".
    /// </remarks>
    private static bool IsReporterBacked(string extension) =>
        ReporterForExtension.TryGetValue(extension, out var option)
        && option.StartsWith("--report", StringComparison.Ordinal);

    /// <summary>
    /// The report kinds <c>build.cs</c> holds in its one <c>ReportKinds</c> list, which the post-run
    /// guard reads (#276).
    /// </summary>
    /// <remarks>
    /// Parsed out of the script rather than restated here, for the same reason the list exists at
    /// all: a second hand-maintained copy of "which kinds matter" is the drift that left the html
    /// promised but unguarded in the first place.
    /// </remarks>
    private static List<string> GuardedReportKinds(string build)
    {
        var list = Regex.Match(build, @"ReportKinds\s*=\s*\[(?<kinds>[^\]]*)\]");

        list.Success.ShouldBeTrue(
            "build.cs no longer holds its guarded report kinds in one ReportKinds list (#276)");

        var kinds = Regex
            .Matches(list.Groups["kinds"].Value, @"""(?<kind>[^""]+)""")
            .Select(match => match.Groups["kind"].Value)
            .ToList();

        // An empty list would satisfy every caller. The outer match
        // succeeds on ANY bracketed initializer, so entries that stop being string literals — a
        // refactor to `[TrxGlob, HtmlGlob]` or `[.. DefaultReports]` — would return an empty list
        // here with nothing thrown, and every "no kind is unguarded" assertion downstream is of the
        // form an empty list satisfies trivially.
        kinds.ShouldNotBeEmpty(
            "ReportKinds holds no string-literal globs this file can read, so every "
            + "assertion derived from it would pass vacuously");

        return kinds;
    }

    /// <summary>
    /// The upload step as it appears <em>within that job</em> — so an assertion about it cannot be
    /// answered by an identically-named step sitting in a sibling job — or <c>null</c> when that job
    /// has no such step.
    /// </summary>
    /// <remarks>
    /// Non-asserting since #267. The asserting form threw from in here, so deleting one upload step
    /// reddened five tests: the one whose actual subject is "every such job uploads" named the
    /// offending job cleanly, and the other four died inside this helper, presented as a fault in the
    /// shared reader rather than in the workflow.
    /// <para>
    /// What changed is the <em>message</em>, not the count. Measured on <c>ci.yml</c>: five tests were
    /// red before and five are red after — but where four used to read
    /// <c>Array.FindIndex(…) should be greater than or equal to 0 but was -1</c>, all five now name
    /// <c>ci.yml / build-and-test</c> as an offender. The count cannot fall; every one of these claims
    /// is genuinely unsatisfied by a job with no upload step.
    /// </para>
    /// </remarks>
    /// <remarks>
    /// The <c>job.ToString()</c> is not decoration. Absence comes back as <c>null</c> and is reported by
    /// the caller — but an <em>ambiguous</em> name (this job carrying two identically-named upload steps,
    /// which is legal YAML) still throws from inside the reader, and without a scope description that
    /// failure reads "the searched text has 2 steps named …" across all five assertions: precisely the
    /// undifferentiated shared-reader failure #267 set out to remove, reintroduced by omission.
    /// </remarks>
    private static string? UploadStep(TestRunningJob job) =>
        WorkflowSource.TryStepNamed(job.Text, UploadStepName, job.ToString());

    /// <summary>
    /// Whether <paramref name="job" />'s upload step fails <paramref name="claim" /> — including by
    /// not existing at all.
    /// </summary>
    /// <remarks>
    /// The absence rule lives here, once, rather than inline at each assertion below. Restating
    /// <c>is not { } step ||</c> per call site puts a vacuity hole one forgotten clause away: written
    /// as <c>is { } step &amp;&amp;</c>, a missing step reads as *satisfying* the claim, which is the
    /// silence this file guards against everywhere else (see <see cref="JobsThatRunTests" />). Absence
    /// offends every claim here — a step that is not there has no <c>if: always()</c>, and equally
    /// does not "avoid the stale glob" in any sense worth being green about.
    /// <para>
    /// That <c>&amp;&amp;</c> inversion is no longer a hazard a reader has to hold in mind (#303):
    /// <see cref="Every_Upload_Claim_Should_Report_A_Job_That_Has_No_Upload_Step" /> drives every claim
    /// over a synthetic job that lacks the step and fails if any of them lets it pass. Before that, the
    /// branch was reachable only by hand — #267 verified it by deleting the step from <c>ci.yml</c> and
    /// reverting, which proved the behaviour once and could not prove it again.
    /// </para>
    /// </remarks>
    private static bool UploadStepFails(TestRunningJob job, Func<string, bool> claim) =>
        UploadStep(job) is not { } step || !claim(step);

    /// <summary>
    /// The jobs in <paramref name="jobs" /> whose upload step fails <paramref name="claim" /> —
    /// including by not existing.
    /// </summary>
    /// <remarks>
    /// Takes the job set rather than reading <see cref="JobsThatRunTests" /> itself (#303), and that
    /// parameter is the whole point: every real test-running job has the upload step, so a test that
    /// cannot supply its own jobs cannot reach the "the step is missing" branch at all. The five
    /// assertions below pass <see cref="JobsThatRunTests" />; the coverage test passes a synthetic pair.
    /// <para>
    /// The vacuity guard stays in <see cref="JobsThatRunTests" /> rather than moving here — a hand-built
    /// list cannot be accidentally empty, and asserting non-emptiness of the *caller's* argument would
    /// make the synthetic case impossible to express.
    /// </para>
    /// </remarks>
    private static List<TestRunningJob> UploadOffenders(
        IReadOnlyList<TestRunningJob> jobs,
        Func<string, bool> claim) =>
        jobs.Where(j => UploadStepFails(j, claim)).ToList();

    /// <summary>
    /// The jobs with no upload step at all — <see cref="UploadOffenders" /> under a claim every present
    /// step satisfies.
    /// </summary>
    /// <remarks>
    /// Named rather than spelled `_ =&gt; true` at the call site: "jobs that fail an always-true claim"
    /// is a double negative the reader has to unfold before it reads as "jobs with no step".
    /// </remarks>
    private static List<TestRunningJob> UploadMissing(IReadOnlyList<TestRunningJob> jobs) =>
        UploadOffenders(jobs, _ => true);

    // The four content claims, each defined ONCE. The `[Fact]` that holds a claim against the real
    // workflows and the coverage `[Theory]` that proves the claim reports an offender both reference
    // the same delegate — a dictionary of re-typed copies would let the two drift apart silently, which
    // is the failure this file exists to prevent rather than to commit.

    /// <summary>
    /// `if: always()` is the entire point of the artifact (#225): the failure path is the only one worth
    /// preserving, and it is exactly the path a bare step skips.
    /// </summary>
    private static readonly Func<string, bool> RunsOnFailure =
        s => s.Contains("if: always()", StringComparison.Ordinal);

    /// <summary>
    /// Asserted as the whole <c>path:</c> value, not as a substring: <c>name: test-results</c> names the
    /// artifact and would otherwise satisfy a claim about where it is read from.
    /// </summary>
    private static readonly Func<string, bool> PointsAtTheDirectoryTheBuildFills =
        s => s.Split('\n').Any(line => line.Trim() == "path: test-results");

    /// <summary>
    /// Until #231 the per-assembly logs landed under <c>**/TestResults/</c>; <c>--results-directory</c>
    /// moved them, so that glob now matches nothing on every run.
    /// </summary>
    private static readonly Func<string, bool> AvoidsThePathTheBuildNoLongerFills =
        s => !s.Contains("**/TestResults/", StringComparison.Ordinal);

    /// <summary>
    /// These steps run under <c>if: always()</c>, which includes runs that failed before any test
    /// executed and therefore before <c>test-results/</c> existed.
    /// </summary>
    private static readonly Func<string, bool> ToleratesAMissingPath =
        s => s.Contains("if-no-files-found: ignore", StringComparison.Ordinal);

    /// <summary>The four content claims by name, for the coverage theories below.</summary>
    private static readonly IReadOnlyDictionary<string, Func<string, bool>> UploadClaims =
        new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal)
        {
            ["if: always()"] = RunsOnFailure,
            ["path: test-results"] = PointsAtTheDirectoryTheBuildFills,
            ["avoids **/TestResults/"] = AvoidsThePathTheBuildNoLongerFills,
            ["if-no-files-found: ignore"] = ToleratesAMissingPath,
        };

    /// <summary>
    /// The upload step as all three workflows really write it — copied from <c>ci.yml</c> rather than
    /// simplified.
    /// </summary>
    /// <remarks>
    /// The <c>name: test-results</c> line matters: it is the exact key
    /// <see cref="PointsAtTheDirectoryTheBuildFills" /> exists to tell apart from <c>path:</c>, so a
    /// fixture that dropped it could not exercise the one discrimination that claim makes.
    /// </remarks>
    private const string ConformingUploadStep = """
                                                  - name: 'Publish: test-results'
                                                    if: always()
                                                    uses: actions/upload-artifact@v7
                                                    with:
                                                      name: test-results
                                                      path: test-results
                                                      if-no-files-found: ignore
                                                """;

    private static TestRunningJob Job(string name, string steps) =>
        new("fixture.yml", name, $"steps:\n{steps}");

    /// <summary>A step satisfying every content claim except the named one.</summary>
    public static TheoryData<string, string> StepsViolatingOneClaim() => new()
    {
        { "if: always()", WithoutLine(ConformingUploadStep, "if: always()") },
        { "path: test-results", ConformingUploadStep.Replace("path: test-results", "path: test-results/**", StringComparison.Ordinal) },
        // Adds the stale glob rather than replacing the good path, so this violates that claim ALONE.
        { "avoids **/TestResults/", ConformingUploadStep.Replace("      path: test-results\n", "      path: test-results\n      extra: '**/TestResults/'\n", StringComparison.Ordinal) },
        { "if-no-files-found: ignore", WithoutLine(ConformingUploadStep, "if-no-files-found: ignore") },
    };

    private static string WithoutLine(string step, string marker) =>
        string.Join('\n', step.Split('\n').Where(l => !l.Contains(marker, StringComparison.Ordinal)));

    public static TheoryData<string> UploadClaimNames() => [.. UploadClaims.Keys];

    [Theory]
    [MemberData(nameof(UploadClaimNames))]
    public void Every_Upload_Claim_Should_Report_A_Job_With_No_Upload_Step(string claimName)
    {
        // The branch this pins (#267, PR #287) shipped verified only by hand — deleting the step from
        // ci.yml, watching the tests name the job, then reverting. It fires exactly when this file does
        // its job, but it cannot fire in a *green* run, because every real test-running job has the
        // step. So writing `is { } step &&` instead of `is not { } step ||` would ship green, and a
        // missing upload would read as *satisfying* every claim.
        //
        // The conforming job is in the same call on purpose: passed one job at a time, this would pass
        // just as happily against a helper that returned the whole list whenever any member offended —
        // which in production (three jobs) would destroy the "names the offending job" property.
        var missing = Job("build", "  - name: 'Run: Test'\n    run: dotnet run build.cs -- test");

        UploadOffenders([Job("good", ConformingUploadStep), missing], UploadClaims[claimName])
            .ShouldBe([missing]);
    }

    [Theory]
    [MemberData(nameof(StepsViolatingOneClaim))]
    public void Every_Upload_Claim_Should_Report_A_Step_That_Violates_It(string claimName, string violatingStep)
    {
        // The other half, and the one the absence coverage cannot reach: a step that is PRESENT and
        // wrong. Without it, a `UploadStepFails` that ignored `claim` entirely — reducing all four
        // content assertions to "the step exists" — would pass every test in this file.
        var violating = Job("violates", violatingStep);

        UploadOffenders([Job("good", ConformingUploadStep), violating], UploadClaims[claimName])
            .ShouldBe([violating]);
    }

    [Fact]
    public void A_Conforming_Upload_Step_Should_Offend_No_Claim()
    {
        // The fixture the two theories above lean on has to be conforming, or both of them prove
        // nothing: "reports the offender" is trivially satisfied by a helper that reports everyone.
        var conforming = Job("good", ConformingUploadStep);

        UploadMissing([conforming]).ShouldBeEmpty();

        foreach (var claim in UploadClaims)
        {
            UploadOffenders([conforming], claim.Value)
                .ShouldBeEmpty($"the '{claim.Key}' claim reports a conforming upload step as an offender");
        }
    }

    [Fact]
    public void BuildScript_Should_Not_Use_VSTest_Logger_Or_Results_Settings()
    {
        // Under the old VSTest bridge MTP ignored the results directory and the loggers (#231). In the
        // SDK's native MTP mode (#371) `--logger` is fatal: `dotnet test <csproj> --logger trx` runs
        // zero tests and exits 5, and the VSTest properties are silently inert.
        var build = WorkflowSource.BuildScript;

        build.ShouldNotContain("--logger");
        build.ShouldNotContain("-p:VSTest");
    }

    [Fact]
    public void BuildScript_Should_Emit_Reports_Through_The_Testing_Platform()
    {
        // The native equivalents, which the runner does honour. --results-directory is what puts
        // the trx and html reports under test-results/, the single path all three workflows upload.
        var build = WorkflowSource.BuildScript;

        Enables(build, "--results-directory").ShouldBeTrue();
        Enables(build, "--report-xunit-trx").ShouldBeTrue();
        Enables(build, "--report-xunit-html").ShouldBeTrue();
    }

    [Fact]
    public void BuildScript_Should_Fail_The_Build_When_No_Report_Is_Emitted()
    {
        // The options above are wiring; this is the only assertion that survives the wiring being
        // honoured today and silently dropped tomorrow, exactly as VSTestResultsDirectory was. #231
        // existed because nothing anywhere noticed months of empty output, so the build itself has
        // to notice: no suite found, or a suite with a report missing.
        var build = WorkflowSource.BuildScript;

        build.ShouldMatch(@"suites\.Count == 0\)\s*return new CheckFailed\(");
        build.ShouldMatch(@"problems\.Count == 0 \? new Ok\(\) : new CheckFailed\(");

        GuardedReportKinds(build).ShouldContain("*.trx");
    }

    [Fact]
    public void BuildScript_Should_Assert_A_Report_Per_Suite_And_Framework()
    {
        // "Some suite emitted a trx" is a strictly weaker claim than "each did": with one suite
        // reporting and the other silent, a whole-directory glob stays green while half the artifact
        // is missing. Each suite owns a directory per framework, and the guard looks there (#256).
        var build = WorkflowSource.BuildScript;

        build.ShouldMatch(
            @"""--results-directory"",\s*Path\.GetFullPath\(ResultsFor\(suite\)\)",
            "the runner is not handed the suite's own results directory");

        build.ShouldMatch(
            @"Directory\.GetFiles\(ResultsFor\(suite\), kind\)",
            "the report guard does not look for the reports in the suite's own results directory");

        build.ShouldMatch(
            @"\{suite\.Name\} \{suite\.Framework\} wrote no \{[^}]+\} in \{ResultsFor\(suite\)\}",
            "the missing-report message does not name the suite, the missing kinds and the directory");
    }

    [Fact]
    public void BuildScript_Should_Hold_Its_Guarded_Report_Kinds_In_One_Place()
    {
        var build = WorkflowSource.BuildScript;

        var guarded = GuardedReportKinds(build);

        // Named individually rather than pinned as an exact set: adding a reporter is a legitimate
        // change this must not redden, but dropping either of these two is the regression.
        guarded.ShouldContain("*.trx");
        guarded.ShouldContain("*.html", "the html half of the artifact is unguarded again (#276)");

        // BuildScript is comment-stripped, so only real code can satisfy this.
        build.ShouldMatch(
            @"ReportKinds\.Where\(",
            "the per-suite guard does not read each entry of ReportKinds");
    }

    [Fact]
    public void Test_Target_Should_Guard_Every_Reporter_It_Actually_Enables()
    {
        // The generalisation #276 asked for: not "the html is checked" but "every reporter this
        // build turns on is checked". #256 made the guard per-project and left this axis open, so a
        // runner that kept honouring --report-xunit-trx while dropping --report-xunit-html shipped
        // half an artifact with every check still green.
        //
        // Cross-checked against the ENABLED FLAGS of the `dotnet test` invocation, an independent
        // statement of what the build asks the runner to write, so this reddens on the drift that
        // matters: a reporter enabled but left unguarded.
        var build = WorkflowSource.BuildScript;

        var guarded = GuardedReportKinds(build);

        // Shouldly prints the collection on failure, so this names the offending kind.
        var unguarded = ReporterForExtension
            .Where(pair => IsReporterBacked(pair.Key) && Enables(build, pair.Value))
            .Select(pair => "*." + pair.Key)
            .Where(kind => !guarded.Contains(kind, StringComparer.Ordinal))
            .ToList();

        unguarded.ShouldBeEmpty();
    }

    [Fact]
    public void BuildScript_Should_Ask_For_Reports_Only_From_Suites_That_Completed()
    {
        // A suite that died writes no report either: asking it would report one broken suite twice,
        // the second time as a reporter regression that never happened (#259).
        WorkflowSource.BuildScript.ShouldMatch(
            @"if \(run is not Ok\)[\s\S]{0,200}?ResultsFor\(suite\)[\s\S]{0,40}?else if \(MissingReports\(suite\)");
    }

    [Fact]
    public void BuildScript_Should_Derive_The_Results_Directory_In_Exactly_One_Place()
    {
        // The run, the report guard and the summary must agree on the path (#339), so ResultsFor is
        // the only place that composes it.
        Regex.Matches(WorkflowSource.BuildScript, @"Path\.Combine\(TestResults\b").Count.ShouldBe(1);
    }

    [Fact]
    public void Every_Job_That_Runs_Tests_Should_Upload_The_TestResults_Artifact()
    {
        // In that same job, not merely somewhere in the file: the artifact is uploaded from the
        // workspace the build filled, and a sibling job's workspace is a different one.
        //
        // Asked through the same primitive as the four tests below rather than by a raw substring
        // search, so "present" means the one thing here and there — a step the scan can actually
        // isolate, not merely the text of a `- name:` line appearing somewhere in the job.
        var missing = UploadMissing(JobsThatRunTests());

        missing.ShouldBeEmpty();
    }

    [Fact]
    public void Every_TestResults_Upload_Should_Run_On_Failure()
    {
        // `if: always()` is the entire point of the artifact (#225): the failure path is the only
        // one worth preserving, and it is exactly the path a bare step skips. Microsoft.Testing.
        // Platform prints only a summary line to stdout, so without this a red CI run leaves no
        // record of *which* assertion failed — a cost that was paid for real during #200.
        var offenders = UploadOffenders(JobsThatRunTests(), RunsOnFailure);

        offenders.ShouldBeEmpty();
    }

    [Fact]
    public void Every_TestResults_Upload_Should_Point_At_The_Directory_The_Build_Fills()
    {
        // Asserted as the whole `path:` value, not as a substring: `name: test-results` names the
        // artifact and would otherwise satisfy a claim about where it is read from, and a `path: |`
        // block listing test-results among other globs would satisfy a laxer line-wise check while
        // re-introducing the very globs the next test rejects. All three steps upload exactly one
        // directory, so that is what is pinned.
        var offenders = UploadOffenders(JobsThatRunTests(), PointsAtTheDirectoryTheBuildFills);

        offenders.ShouldBeEmpty();
    }

    [Fact]
    public void No_TestResults_Upload_Should_Point_At_A_Path_The_Build_No_Longer_Fills()
    {
        // Until #231 the per-assembly logs landed in <project>/bin/<cfg>/<tfm>/TestResults/, and
        // ci.yml and continuous.yml globbed for them there because the build's test-results/ was never
        // created. --results-directory moved them, so that glob now matches nothing on every run —
        // the same declared-and-inert shape this issue exists to remove, just one file over. Every
        // target that tests routes through Test, so there is no run in which it could match again.
        // The claim is inverted, so it reads "the step exists AND avoids the stale glob". Absence
        // offends it, even though a step that is not there points at nothing: a missing step makes
        // this test red today by throwing, so letting it read as vacuously satisfied would trade a
        // loud failure for a quieter suite — the opposite of the point.
        var offenders = UploadOffenders(JobsThatRunTests(), AvoidsThePathTheBuildNoLongerFills);

        offenders.ShouldBeEmpty();
    }

    [Fact]
    public void Every_TestResults_Upload_Should_Tolerate_A_Missing_Path()
    {
        // These steps run under `if: always()`, which includes runs that failed in Compile — before
        // any test executed and therefore before test-results/ existed. Without this, upload-artifact
        // warns on a condition that is entirely expected, and a warning nobody can act on is how a
        // real one gets missed. The opposite risk — an *empty* directory passing unremarked — is
        // covered in the build rather than here, by the Assert.NotEmpty on the trx.
        var offenders = UploadOffenders(JobsThatRunTests(), ToleratesAMissingPath);

        offenders.ShouldBeEmpty();
    }
}
