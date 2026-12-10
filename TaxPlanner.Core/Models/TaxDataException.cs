namespace TaxPlanner.Core.Models;

public sealed class TaxDataException(string message) : InvalidOperationException(message);
