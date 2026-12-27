namespace ObdReader.Mobile.Presentation.Report;

/// <param name="Name">"P0401 · Confirmado".</param>
public sealed record ReportRow(string Name, string Value);

/// <param name="Summary">Lo principal de la sección, en una frase. Puede ir vacío.</param>
/// <param name="Note">Una aclaración, al final. Puede ir vacía.</param>
/// <param name="IsProblem">Se resalta: hay una falla o algo vencido.</param>
public sealed record ReportSection(string Title, string Summary, IReadOnlyList<ReportRow> Rows, string Note = "", bool IsProblem = false)
{
    public bool HasSummary => Summary.Length > 0;

    public bool HasNote => Note.Length > 0;
}

/// <summary>El informe para el mecánico, tal como se ve en la app y en el PDF.</summary>
/// <param name="Date">"26 de diciembre de 2026, 15:20".</param>
/// <param name="FileName">Sin nada personal: los nombres de archivo se ven al compartir.</param>
public sealed record DiagnosticReport(string Title, string Date, IReadOnlyList<ReportSection> Sections, string Footer, string FileName);
