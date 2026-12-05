namespace HuellaCarbono.Api.Tests;

public class ReglasRevisionTests
{
    [Theory]
    [InlineData("borrador", "revisado", "revisar")]
    [InlineData("revisado", "aprobado", "aprobar")]
    [InlineData("revisado", "borrador", "devolver")]
    [InlineData("aprobado", "borrador", "devolver")]
    public void TransicionesPermitidas(string desde, string hacia, string accion) =>
        Assert.Equal(accion, ReglasRevision.Accion(desde, hacia));

    [Theory]
    [InlineData("borrador", "aprobado")]   // no se salta la revisión
    [InlineData("aprobado", "revisado")]   // se devuelve a borrador, no a revisado
    [InlineData("borrador", "borrador")]
    [InlineData("revisado", "revisado")]
    [InlineData("aprobado", "aprobado")]
    [InlineData("borrador", "bloqueado")]
    [InlineData("bloqueado", "borrador")]
    [InlineData("borrador", "otro")]
    public void TransicionesNoPermitidas(string desde, string hacia) =>
        Assert.Null(ReglasRevision.Accion(desde, hacia));

    [Theory]
    [InlineData("borrador", null, ErrorMotivo.Requerido)]
    [InlineData("borrador", "   ", ErrorMotivo.Requerido)]
    [InlineData("borrador", "Cantidad no coincide con la factura", ErrorMotivo.Ninguno)]
    [InlineData("revisado", null, ErrorMotivo.Ninguno)]
    [InlineData("aprobado", "", ErrorMotivo.Ninguno)]
    public void SoloDevolverABorradorExigeMotivo(string estadoNuevo, string? motivo, ErrorMotivo esperado) =>
        Assert.Equal(esperado, ReglasRevision.ValidarMotivo(estadoNuevo, motivo));

    [Fact]
    public void MotivoMuyLargo() =>
        Assert.Equal(ErrorMotivo.MuyLargo,
            ReglasRevision.ValidarMotivo("borrador", new string('x', ReglasRevision.LargoMaximoMotivo + 1)));
}
