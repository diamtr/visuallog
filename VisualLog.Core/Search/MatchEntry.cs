namespace VisualLog.Core.Search
{
  public struct MatchEntry
  {
    public int Index { get; set; }
    public int Length { get; set; }

    /// <summary>Which term of the query found it (<see cref="QueryTerm.Index"/>).</summary>
    public int TermIndex { get; set; }
  }
}
