namespace HuellaCarbono.Api;

public sealed record NuevoRegistro(
    long InstalacionId,
    long PeriodoId,
    int CategoriaId,
    DateOnly FechaInicio,
    DateOnly FechaFin,
    decimal Cantidad,
    string Unidad,
    string? ReferenciaDoc,
    long? ProveedorId);

public sealed record ErrorRegistro(long RegistroId, string Mensaje);

public sealed record ResumenCalculo(int Calculados, IReadOnlyList<long> SinFactor, IReadOnlyList<ErrorRegistro> Errores);

public sealed record EdicionRegistro(
    long InstalacionId,
    int CategoriaId,
    DateOnly FechaInicio,
    DateOnly FechaFin, 
    decimal Cantidad,
    string Unidad,
    string? ReferenciaDoc);

public sealed record CredencialesLogin(string? Email, string? Clave);

public sealed record NuevaCuenta(string? Organizacion, string? Pais, string? Nombre, string? Email, string? Clave);

public sealed record CambioClave(string? ClaveActual, string? ClaveNueva);

public sealed record NuevoUsuario(string? Nombre, string? Email, string? Rol, string? ClaveTemporal);

public sealed record EdicionUsuario(string? Nombre, string? Rol, bool? Activo);

public sealed record ClaveTemporal(string? Clave);
