using Monitaris.Shared.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace Monitaris.Server.Services;

public interface IOtpProvider
{
    bool Exists(string otp);
    string GetOtp(string deviceId);
}

public class OtpProvider : IOtpProvider
{
    private static readonly MemoryCache _otpCache = new(new MemoryCacheOptions());

    public bool Exists(string otp)
    {
        return _otpCache.TryGetValue(otp, out _);
    }

    public string GetOtp(string deviceId)
    {
        var otp = RandomGenerator.GenerateString(16);
        _otpCache.Set(otp, deviceId, TimeSpan.FromMinutes(1));
        return otp;
    }

}
