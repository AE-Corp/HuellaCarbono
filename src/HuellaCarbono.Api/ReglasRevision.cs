namespace HuellaCarbono.Api;

public enum ErrorMotivo { Ninguno, Requerido, MuyLargo }

// Flujo de revisión de un registro de actividad: borrador → revisado → aprobado.
// Solo el revisor cambia estados (lo exige la política "Revision"). Un registro revisado o aprobado
// se devuelve a borrador con un motivo obligatorio; uno aprobado no se edita sin devolverlo antes.
public static class ReglasRevision
{
    public const int LargoMaximoMotivo = 500;

    // Acción que registra el historial para pasar de un estado a otro; null si la transición no está permitida.
    public static string? Accion(string desde, string hacia) => (desde, hacia) switch
    {
        ("borrador", "revisado") => "revisar",
        ("revisado", "aprobado") => "aprobar",
        ("revisado" or "aprobado", "borrador") => "devolver",
        _ => null,
    };

    // Volver a borrador (la única forma es devolver el registro) exige motivo.
    public static ErrorMotivo ValidarMotivo(string estadoNuevo, string? motivo)
    {
        if (estadoNuevo == "borrador" && string.IsNullOrWhiteSpace(motivo)) return ErrorMotivo.Requerido;
        if (motivo is not null && motivo.Trim().Length > LargoMaximoMotivo) return ErrorMotivo.MuyLargo;
        return ErrorMotivo.Ninguno;
    }
}
