using System.Diagnostics;
using System.Security.Cryptography;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SkillChargeGeneratorIdempotencyTests
{
    static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static void RunPython(string script)
    {
        var psi = new ProcessStartInfo("python3", script)
        {
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("python3 missing");
        proc.WaitForExit(120_000);
        var err = proc.StandardError.ReadToEnd();
        Assert.True(proc.ExitCode == 0, err);
    }

    [Fact]
    public void Gen_acis_charge_skill_gates_is_idempotent()
    {
        var skills = Path.Combine(RepoRoot, "data", "skills.json");
        Assert.True(File.Exists(skills));

        RunPython("scripts/gen_acis_charge_skill_gates.py");
        string once = Sha256(skills);
        RunPython("scripts/gen_acis_charge_skill_gates.py");
        string twice = Sha256(skills);

        Assert.Equal(once, twice);
    }

    [Fact]
    public void Gen_acis_skill_weapon_lists_is_idempotent()
    {
        var skills = Path.Combine(RepoRoot, "data", "skills.json");
        RunPython("scripts/gen_acis_skill_weapon_lists.py");
        string once = Sha256(skills);
        RunPython("scripts/gen_acis_skill_weapon_lists.py");
        Assert.Equal(once, Sha256(skills));
    }

    [Fact]
    public void Gen_acis_passive_weapon_using_is_idempotent()
    {
        var passives = Path.Combine(RepoRoot, "data", "skill-passives.json");
        RunPython("scripts/gen_acis_passive_weapon_using.py");
        string once = Sha256(passives);
        RunPython("scripts/gen_acis_passive_weapon_using.py");
        Assert.Equal(once, Sha256(passives));
    }

    [Fact]
    public void Gen_acis_skill_cast_conditions_is_idempotent()
    {
        var skills = Path.Combine(RepoRoot, "data", "skills.json");
        RunPython("scripts/gen_acis_skill_cast_conditions.py");
        string once = Sha256(skills);
        RunPython("scripts/gen_acis_skill_cast_conditions.py");
        Assert.Equal(once, Sha256(skills));
    }

    [Fact]
    public void Gen_acis_skill_java_cast_gates_is_idempotent()
    {
        var gates = Path.Combine(RepoRoot, "data", "acis-skill-java-cast-gates.json");
        RunPython("scripts/gen_acis_skill_java_cast_gates.py");
        string once = Sha256(gates);
        RunPython("scripts/gen_acis_skill_java_cast_gates.py");
        Assert.Equal(once, Sha256(gates));
    }
}