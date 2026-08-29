using System.Security.Cryptography;
using System.Text;

namespace Nimbi.Api.Libraries;

public static class NimbiId
{
    public static Guid From(string key)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("nimbi:" + key));
        return new Guid(hash);
    }
}
