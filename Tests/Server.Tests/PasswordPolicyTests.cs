using Microsoft.AspNetCore.Identity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Monitaris.Server.Auth;
using Monitaris.Server.Models;
using Monitaris.Shared.Entities;
using System;

namespace Monitaris.Server.Tests;

[TestClass]
public class PasswordPolicyTests
{
    private static MonitarisUser User() => new()
    {
        UserName = "joana.silva@empresa.com",
        Email = "joana.silva@empresa.com",
        FirstName = "Joana",
        LastName = "Silva",
        OrganizationID = "org"
    };

    [TestMethod]
    public void Defaults_MatchPreviousRules()
    {
        var settings = new SettingsModel().Normalize();
        Assert.AreEqual(0, PasswordPolicy.Validate(settings, "Remoto2026", User()).Count);
        Assert.AreEqual(1, PasswordPolicy.Validate(settings, "remoto2026", User()).Count);   // sem maiúscula
        Assert.IsTrue(PasswordPolicy.Validate(settings, "Ab1", User()).Count >= 1);           // curta
    }

    [TestMethod]
    public void SymbolAndPersonalInfo_AreEnforced()
    {
        var settings = new SettingsModel { PasswordRequireSymbol = true, PasswordMinLength = 10 }.Normalize();
        CollectionAssert.Contains(PasswordPolicy.Validate(settings, "Remoto20261", User()), "A senha precisa ter um símbolo (ex.: ! @ # $ %).");
        Assert.AreEqual(0, PasswordPolicy.Validate(settings, "Remoto#2026", User()).Count);
        CollectionAssert.Contains(PasswordPolicy.Validate(settings, "Joana#2026x", User()), "A senha não pode conter o seu e-mail ou nome.");
    }

    [TestMethod]
    public void Normalize_ClampsValues()
    {
        var settings = new SettingsModel { PasswordMinLength = 2, LockoutMinutes = 0, LockoutMaxFailedAttempts = -3 }.Normalize();
        Assert.AreEqual(6, settings.PasswordMinLength);
        Assert.AreEqual(1, settings.LockoutMinutes);
        Assert.AreEqual(0, settings.LockoutMaxFailedAttempts);
    }

    [TestMethod]
    public void Expiry_UsesChangeDate()
    {
        var settings = new SettingsModel { PasswordMaxAgeDays = 90 };
        var user = User();
        user.PasswordHash = "hash";
        user.PasswordChangedAt = DateTimeOffset.Now.AddDays(-91);
        Assert.IsTrue(PasswordPolicy.IsExpired(settings, user, DateTimeOffset.Now));
        user.PasswordChangedAt = DateTimeOffset.Now.AddDays(-10);
        Assert.IsFalse(PasswordPolicy.IsExpired(settings, user, DateTimeOffset.Now));
        settings.PasswordMaxAgeDays = 0;
        user.PasswordChangedAt = DateTimeOffset.Now.AddDays(-1000);
        Assert.IsFalse(PasswordPolicy.IsExpired(settings, user, DateTimeOffset.Now));
    }

    [TestMethod]
    public void Lockout_IsAppliedToIdentityOptions()
    {
        var options = new IdentityOptions();
        PasswordPolicy.ApplyLockout(options, new SettingsModel { LockoutMaxFailedAttempts = 3, LockoutMinutes = 30 });
        Assert.AreEqual(3, options.Lockout.MaxFailedAccessAttempts);
        Assert.AreEqual(TimeSpan.FromMinutes(30), options.Lockout.DefaultLockoutTimeSpan);
        Assert.IsTrue(options.Lockout.AllowedForNewUsers);

        PasswordPolicy.ApplyLockout(options, new SettingsModel { LockoutMaxFailedAttempts = 0 });
        Assert.AreEqual(int.MaxValue, options.Lockout.MaxFailedAccessAttempts);
    }
}
