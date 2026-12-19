using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using IntelOrca.Biohazard.REE.Package;
using Spectre.Console;
using Spectre.Console.Cli;

namespace IntelOrca.Biohazard.REEUtils.Commands
{
    internal sealed class UnpackCommand : AsyncCommand<UnpackCommand.Settings>
    {
        public sealed class Settings : CommandSettings
        {
            [Description("Input pak file")]
            [CommandArgument(0, "<input>")]
            public required string InputPath { get; init; }

            [CommandOption("-o|--output")]
            public string? OutputPath { get; init; }

            [CommandOption("-g|--game")]
            public string? Game { get; init; }

            [CommandOption("-l|--pak-list")]
            public string? PakListPath { get; init; }

            [Description("For a game install directory, only layer patch paks numbered up to N, e.g. to skip mods installed as higher-numbered .patch_NNN.pak files")]
            [CommandOption("--max-patch <N>")]
            [NonNegative("--max-patch")]
            public int MaxPatch { get; init; } = int.MaxValue;
        }

        public override ValidationResult Validate(CommandContext context, Settings settings)
        {
            if (!File.Exists(settings.InputPath) && !Directory.Exists(settings.InputPath))
            {
                return ValidationResult.Error($"{settings.InputPath} not found");
            }
            if (settings.PakListPath != null)
            {
                if (!File.Exists(settings.PakListPath))
                {
                    return ValidationResult.Error($"{settings.PakListPath} not found");
                }
            }
            else if (settings.Game == null)
            {
                return ValidationResult.Error($"A game or pak list must be specified.");
            }
            return base.Validate(context, settings);
        }

        public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
        {
            IPakFile pakFile;
            if (File.Exists(settings.InputPath))
            {
                pakFile = new PakFile(settings.InputPath);
            }
            else
            {
                pakFile = new RePakCollection(settings.InputPath, settings.MaxPatch);
            }

            var outputPath = settings.OutputPath;
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Environment.CurrentDirectory;
            }

            var pakList = settings.PakListPath == null
                ? EmbeddedData.GetPakList(settings.Game!) ?? throw new Exception($"{settings.Game} not recognized.")
                : new PakList(File.ReadAllText(settings.PakListPath));

            var hashes = pakFile.FileHashes;
            for (var i = 0; i < hashes.Length; i++)
            {
                var entryHash = hashes[i];
                var entryPath = pakList.GetPath(entryHash);
                if (entryPath == null)
                {
                    AnsiConsole.WriteLine($"No file name found for hash: {entryHash}");
                }
                else
                {
                    var fullPath = Path.Combine(outputPath, entryPath);
                    var data = pakFile.GetEntryData(entryHash)!;
                    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                    await File.WriteAllBytesAsync(fullPath, data);
                    AnsiConsole.WriteLine(entryPath);
                }
            }
            return 0;
        }
    }
}
