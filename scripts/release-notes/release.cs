#!/usr/bin/env dotnet
#:property PublishAot=false
// Turns the release notes that were merged since the last release into the notes of a version. Run from anywhere in the repository:
//
//     dotnet run scripts/release-notes/release.cs -- 2.2.0              release: move src/release-notes/unreleased to 2.2.0
//     dotnet run scripts/release-notes/release.cs -- 2.2.0 --date 2027-01-15
//     dotnet run scripts/release-notes/release.cs -- 2.1.0 --notes-only write the GitHub notes of a version again, change nothing
//
// A release does three things with the same entries: the app shows them under "What's new" (as a draft until the operator
// publishes them in the admin panel), the website lists them (scripts/website/build.cs) and GitHub gets its release notes. This
// script moves the files, writes the date and writes the Markdown for GitHub. It does not commit, tag or publish anything:
// commit the moved files with the release, then create the GitHub release with the command it prints.
#:property Nullable=enable
#:property ImplicitUsings=enable

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

const string Unreleased = "unreleased";

if (args.Length == 0 || !Regex.IsMatch(args[0], @"^\d+\.\d+\.\d+$"))
{
    Console.Error.WriteLine("usage: dotnet run scripts/release-notes/release.cs -- <version like 2.2.0> [--date yyyy-MM-dd] [--out <file>] [--notes-only]");
    return 1;
}

var version = args[0];
var notesOnly = args.Contains("--notes-only");
var date = Option("--date") is { } d ? DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture) : DateOnly.FromDateTime(DateTime.Today);

var root = FindRoot();
var notes = Path.Combine(root, "src", "release-notes");
var source = Path.Combine(notes, Unreleased);
var target = Path.Combine(notes, version);
var outFile = Option("--out") ?? Path.Combine(Path.GetTempPath(), $"clubnetz-release-{version}.md");

if (!notesOnly)
{
    var files = Directory.Exists(source) ? Directory.GetFiles(source, "*.json").Where(f => !Path.GetFileName(f).StartsWith('_')).Order().ToList() : [];
    if (files.Count == 0)
    {
        Console.Error.WriteLine($"error: {Path.GetRelativePath(root, source)} has no entries. Nothing to release (use --notes-only to write the notes of {version} again).");
        return 1;
    }

    if (Directory.Exists(target))
    {
        Console.Error.WriteLine($"error: {Path.GetRelativePath(root, target)} exists already.");
        return 1;
    }

    Directory.CreateDirectory(target);
    foreach (var file in files)
        File.Move(file, Path.Combine(target, Path.GetFileName(file)));
    File.WriteAllText(Path.Combine(target, "_release.json"), $"{{ \"date\": \"{date:yyyy-MM-dd}\" }}\n", new UTF8Encoding(false));
    Console.WriteLine($"Moved {files.Count} entries to {Path.GetRelativePath(root, target)} (released on {date:yyyy-MM-dd}).");
}
else if (!Directory.Exists(target))
{
    Console.Error.WriteLine($"error: {Path.GetRelativePath(root, target)} does not exist.");
    return 1;
}

var entries = Directory.GetFiles(target, "*.json").Where(f => !Path.GetFileName(f).StartsWith('_'))
    .Select(f => (File: Path.GetFileNameWithoutExtension(f), Node: JsonNode.Parse(File.ReadAllText(f))!.AsObject()))
    .OrderBy(e => (int?)e.Node["order"] ?? 0).ThenBy(e => e.File, StringComparer.Ordinal)
    .Select(e => e.Node).ToList();

// GitHub is read by people who host or build Clubnetz, in English. The clubs read the same entries in the app, in their language.
var markdown = new StringBuilder();
(string Audience, string Heading)[] sections =
[
    ("members", "New for members"),
    ("staff", "New for the people who run a club"),
    ("admins", "New for club admins"),
];
foreach (var (audience, heading) in sections)
{
    var group = entries.Where(e => ((string?)e["audience"] ?? "members") == audience).ToList();
    if (group.Count == 0)
        continue;

    markdown.Append("## ").Append(heading).Append("\n\n");
    foreach (var entry in group)
    {
        var text = entry["en"]!.AsObject();
        markdown.Append("### ").Append((string)text["title"]!).Append("\n\n").Append((string)text["text"]!).Append("\n\n");
    }
}

markdown.Append("In the app these notes are under *What's new*, in English and German: https://clubnetz.app/whats-new/\n");
File.WriteAllText(outFile, markdown.ToString(), new UTF8Encoding(false));

Console.WriteLine($"GitHub notes written to {outFile}");
Console.WriteLine();
Console.WriteLine("Next:");
if (!notesOnly)
{
    Console.WriteLine("  1. dotnet run scripts/website/build.cs        (the changelog of the website)");
    Console.WriteLine("  2. commit src/release-notes and website/ with the release");
    Console.WriteLine($"  3. gh release create v{version} --title \"Clubnetz {version}\" --notes-file \"{outFile}\"   (add technical notes as you like)");
    Console.WriteLine("  4. after the deployment: Admin panel > What's new > Publish");
}
else
{
    Console.WriteLine($"  gh release edit v{version} --notes-file \"{outFile}\"");
}

return 0;

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static string FindRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git")) && !File.Exists(Path.Combine(dir.FullName, ".git")))
        dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Run this inside the repository.");
}
