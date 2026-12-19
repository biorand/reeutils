using System;
using Spectre.Console;
using Spectre.Console.Cli;

namespace IntelOrca.Biohazard.REEUtils.Commands
{
    /// <summary>
    /// Rejects a negative value for an integer command option.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class NonNegativeAttribute(string optionName) : ParameterValidationAttribute(errorMessage: null!)
    {
        public override ValidationResult Validate(CommandParameterContext context)
        {
            return context.Value is int value && value < 0
                ? ValidationResult.Error($"{optionName} must not be negative.")
                : ValidationResult.Success();
        }
    }
}
