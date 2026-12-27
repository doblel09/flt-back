using System.Security.Cryptography;
using System.Text;
using Flt.Application.Auth;

namespace Flt.Application.Visits;

/// <summary>
/// 028.95: lo que se guarda de la dirección del visitante en lugar de la dirección. Sirve para contar apartados y fotos por dirección
/// sin conservar el dato personal.
/// </summary>
public interface IVisitorAddressHasher
{
    string Hash(string address);
}

/// <summary>
/// HMAC-SHA256 con una clave derivada de <c>Auth:SigningKey</c> para este único uso: sin la clave del servidor, un hash de IPv4 se
/// revierte probando las 4 mil millones de direcciones. 43 caracteres (base64 sin relleno).
/// </summary>
public sealed class VisitorAddressHasher(AuthOptions auth) : IVisitorAddressHasher
{
    public string Hash(string address)
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes("flt.visitor-address.v1|" + (auth.SigningKey ?? "")));
        return Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(address))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
