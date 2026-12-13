<#
  Builds Diadem Explorer, publishes it as a GitHub release, and updates repo.json (the XIVLauncher plugin list).

  Usage (from this folder, after bumping <Version> in DiademExplorer\DiademExplorer.csproj):
      .\release.ps1 -Notes "What changed"

  Needs: .NET SDK, git, and the GitHub CLI signed in (gh auth login).
#>
param([string]$Notes = "")

# Native tools (gh, git) write normal progress to stderr, which Windows PowerShell 5 turns into errors under
# 'Stop'. So keep 'Continue' and check exit codes instead.
$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot
$proj = Join-Path $root 'DiademExplorer\DiademExplorer.csproj'

# Version from the project file
[xml]$csproj = Get-Content $proj
$version = @($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw "No <Version> in $proj" }
$tag = "v$version"

# Build into its own folder (DalamudPackager writes latest.zip and the manifest there). Not bin\Release, so a
# dev copy of the plugin loaded in game isn't reloaded (which would stop a run in progress).
$publish = Join-Path $root 'publish'
dotnet build $proj -c Release -o $publish
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
$out = Join-Path $publish 'DiademExplorer'
$zip = Join-Path $out 'latest.zip'
$manifest = Get-Content (Join-Path $out 'DiademExplorer.json') -Raw | ConvertFrom-Json

# GitHub release with the zip
$repo = gh repo view --json nameWithOwner -q .nameWithOwner
if ($LASTEXITCODE -ne 0 -or -not $repo) { throw "Not a GitHub repo, or gh isn't signed in" }
$null = gh release view $tag 2>&1
if ($LASTEXITCODE -eq 0) {
    gh release upload $tag $zip --clobber
} else {
    gh release create $tag $zip --title "Diadem Explorer $version" --notes $Notes
}
if ($LASTEXITCODE -ne 0) { throw "Release upload failed" }

# repo.json: what XIVLauncher reads from the custom repository URL
$download = "https://github.com/$repo/releases/download/$tag/latest.zip"
$entry = [ordered]@{
    Author              = $manifest.Author
    Name                = $manifest.Name
    InternalName        = $manifest.InternalName
    AssemblyVersion     = $manifest.AssemblyVersion
    Description         = $manifest.Description
    Punchline           = $manifest.Punchline
    ApplicableVersion   = 'any'
    RepoUrl             = "https://github.com/$repo"
    Tags                = $manifest.Tags
    DalamudApiLevel     = $manifest.DalamudApiLevel
    AcceptsFeedback     = $false
    DownloadLinkInstall = $download
    DownloadLinkUpdate  = $download
    DownloadLinkTesting = $download
    LastUpdate          = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
}
$json = ConvertTo-Json -InputObject @($entry) -Depth 5
[IO.File]::WriteAllText((Join-Path $root 'repo.json'), $json, (New-Object Text.UTF8Encoding($false)))

git -C $root add repo.json
git -C $root commit -m "Release $version" 2>&1 | Out-Null
git -C $root push 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "git push failed" }

Write-Host ""
Write-Host "Released $version."
Write-Host "Custom repository URL for XIVLauncher:"
Write-Host "  https://raw.githubusercontent.com/$repo/main/repo.json"
