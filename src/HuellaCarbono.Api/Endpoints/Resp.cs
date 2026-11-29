namespace HuellaCarbono.Api.Endpoints;

public static class Resp
{
    public static IResult Error(int estado, string codigo, string mensaje) =>
        Results.Json(new { codigo, mensaje }, statusCode: estado);
}
