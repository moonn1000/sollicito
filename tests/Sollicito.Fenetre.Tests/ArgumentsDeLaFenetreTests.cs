namespace Sollicito.Fenetre.Tests;

/// <summary>
/// Les arguments que la fenêtre donne au navigateur (#155, #156, #158) : le contournement du proxy ne vise que l'origine de
/// l'interface, et une autre origine est refusée. Ce qu'ils coupent dans la vraie fenêtre se teste par Playwright
/// (<c>interface/tests-fenetre/sorties.test.ts</c>).
/// </summary>
public sealed class ArgumentsDeLaFenetreTests
{
    [Fact]
    public void Le_proxy_n_est_contourne_que_pour_l_origine_de_l_interface()
    {
        var arguments = ArgumentsDeLaFenetre.Pour(new Uri("http://127.0.0.1:54321/"));

        Assert.Equal(
            "--enable-features=NoStatePrefetchHoldback --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" --proxy-server=http://0.0.0.0:1 --proxy-bypass-list=\"<-loopback>;127.0.0.1:54321\"",
            arguments);
    }

    [Theory]
    [InlineData("http://localhost:54321/")]
    [InlineData("https://127.0.0.1:54321/")]
    [InlineData("http://127.0.0.2:54321/")]
    [InlineData("http://[::1]:54321/")]
    public void Une_autre_origine_que_http_sur_127_0_0_1_est_refusee(string origine)
    {
        Assert.Throws<InvalidOperationException>(() => ArgumentsDeLaFenetre.Pour(new Uri(origine)));
    }
}
