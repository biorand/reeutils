using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using IntelOrca.Biohazard.REE.Rsz;
using Spectre.Console;
using Spectre.Console.Cli;

namespace IntelOrca.Biohazard.REEUtils.Commands
{
    internal sealed class ClassCommand : AsyncCommand<ClassCommand.Settings>
    {
        public sealed class Settings : CommandSettings
        {
            [CommandOption("-g|--game")]
            public string? Game { get; init; }

            [CommandOption("--enums")]
            public bool GenerateEnums { get; init; }

            [Description("Fully-qualified RSZ type name")]
            [CommandArgument(0, "[args...]")]
            public string[] TypeNames { get; init; } = [];
        }

        public override ValidationResult Validate(CommandContext context, Settings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.Game))
            {
                return ValidationResult.Error("Game not specified. Use -g <game>.");
            }

            return base.Validate(context, settings);
        }

        public override Task<int> ExecuteAsync(CommandContext context, Settings settings)
        {
            var repo = GetRszTypeRepository(settings.Game!)
                ?? throw new Exception($"{settings.Game} not recognized.");

            var types = settings.TypeNames.Select(x => GetType(repo, x)).Distinct().ToArray();
            if (types.Any(x => x == null))
            {
                return Task.FromResult(ExitCodes.Help);
            }

            var writer = new RszTypeCsharpWriter
            {
                GenerateEnums = settings.GenerateEnums
            };
            var code = writer.Generate(types!);
            if (code.Length != 0)
            {
                Console.WriteLine(code);
            }

            // The writer skips engine types (and enums without --enums), so describe their layout
            // instead of printing nothing.
            foreach (var type in types!)
            {
                if (writer.Generate([type!]).Length == 0)
                {
                    WriteTypeSummary(type!);
                }
            }
            return Task.FromResult(ExitCodes.Ok);
        }

        private static void WriteTypeSummary(RszType type)
        {
            var parent = type.Parent == null ? "" : $" : {type.Parent.Name}";
            var reason = type.IsEnum
                ? "is an enum; pass --enums to generate it."
                : "is an engine type; no C# class is generated for it.";
            Console.WriteLine($"// {type.Name}{parent} {reason}");
            Console.WriteLine($"// id 0x{type.Id:x8}, crc 0x{type.Crc:x8}, {type.Fields.Length} field(s)");
            foreach (var f in type.Fields)
            {
                var fieldType = f.ObjectType?.Name ?? f.Type.ToString();
                var array = f.IsArray ? "[]" : "";
                Console.WriteLine($"//   {fieldType}{array} {f.Name}");
            }
        }

        private static RszType? GetType(RszTypeRepository repo, string name)
        {
            var type = repo.FromName(name);
            if (type == null)
            {
                var suggestions = repo.Types
                    .Where(x =>
                        !x.Name.ContainsAny(['[', ']', '<', '>', '`']) &&
                        x.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToArray();

                if (suggestions.Length == 1)
                {
                    type = repo.FromName(suggestions[0]);
                }

                if (type == null)
                {
                    if (suggestions.Length == 0)
                    {
                        AnsiConsole.Error.MarkupLine($"[red]Type {Markup.Escape(name)} not found.[/]");
                    }
                    else
                    {
                        AnsiConsole.Error.MarkupLine($"[red]Type {Markup.Escape(name)} not found. Did you mean:[/]");
                        foreach (var suggestion in suggestions)
                        {
                            AnsiConsole.Error.MarkupLine($"[red]- {Markup.Escape(suggestion)}[/]");
                        }
                    }
                }
            }
            return type;
        }

        private static RszTypeRepository? GetRszTypeRepository(string game)
        {
            var rszJsonGz = EmbeddedData.GetFile($"rsz{game}.json.gz");
            if (rszJsonGz == null)
                return null;

            return RszRepositorySerializer.Default.FromJsonGz(rszJsonGz);
        }
    }
}
