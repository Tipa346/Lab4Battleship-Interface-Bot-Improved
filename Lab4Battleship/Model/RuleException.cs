namespace Lab4Battleship.Model;
public sealed class RuleException : Exception
{
    public RuleException(string message) : base(message) { }
}
