namespace ObdReader.Mobile.Presentation.Services;

// Contratos de los hitos siguientes (docs/ANDROID.md §3 y §10). Nadie los implementa ni los usa todavía.

/// <summary>M4 (en pausa): enlaza la app a la red WiFi del adaptador, que no tiene internet.</summary>
public interface IWifiBinder
{
    Task BindAsync(CancellationToken ct = default);

    void Unbind();
}
