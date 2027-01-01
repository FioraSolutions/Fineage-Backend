namespace Fineage.QaBots.Panel;

public enum QaPanelAccountMode
{
    /// <summary>Local dev: load-test account prefix + <c>FINEAGE_LOGIN_LOADTEST_PASSWORD</c>.</summary>
    LoadTest,
    /// <summary>Pre-created retail accounts from the panel credentials file (no load-test env).</summary>
    Production,
}