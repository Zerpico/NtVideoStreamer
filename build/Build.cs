using System;
using System.Linq;
using Nuke.Common;
using Nuke.Common.Execution;
using Nuke.Common.Git;
using Nuke.Common.IO;
using Nuke.Common.ProjectModel;
using Nuke.Common.Tools.DotNet;
using Nuke.Common.Utilities.Collections;
using static Nuke.Common.EnvironmentInfo;
using static Nuke.Common.IO.PathConstruction;
using static Nuke.Common.Tools.DotNet.DotNetTasks;

class Build : NukeBuild
{
    /// Support plugins are available for:
    ///   - JetBrains ReSharper        https://nuke.build/resharper
    ///   - JetBrains Rider            https://nuke.build/rider
    ///   - Microsoft VisualStudio     https://nuke.build/visualstudio
    ///   - Microsoft VSCode           https://nuke.build/vscode

    public Project GetProject(string projectName) => Solution.GetAllProjects(projectName).First();
    public static int Main () => Execute<Build>(x => x.Compile);

    [Parameter("Configuration to build - Default is 'Debug' (local) or 'Release' (server)")]
    readonly Configuration Configuration = IsLocalBuild ? Configuration.Debug : Configuration.Release;

    [Solution] readonly Solution Solution;
    [GitRepository] readonly GitRepository GitRepository;

    AbsolutePath BackendProject => RootDirectory / "src" / "NtStreamer.App" / "App.csproj";
    AbsolutePath FrontendProject => RootDirectory / "src" / "NtStreamer.Frontend.App" / "Frontend.App.csproj";

    AbsolutePath BackendOutput => RootDirectory / "output" / "backend";
    AbsolutePath FrontendOutput => RootDirectory / "output" / "frontend";

    Target Clean => _ => _
        .Executes(() =>
        {
            foreach (var directoryToClean in SolutionRootFolder.GlobDirectories("**/bin"))
            {
                directoryToClean.DeleteDirectory();
            }
        });

    Target Restore => _ => _
        .DependsOn(Clean)
        .Executes(() =>
        {
            DotNetRestore(s => s
                .SetProjectFile(BackendProject));
        });

    Target Compile => _ => _
        .DependsOn(Restore)
        .Executes(() =>
        {
            DotNetPublish(s => s
                .SetProject(BackendProject)
                .SetConfiguration(Configuration)
                .EnableSelfContained()
                .EnablePublishSingleFile()  
                .SetRuntime("win-x64")
                .EnablePublishTrimmed()                
                .EnableNoRestore()                
            );
        });

}
