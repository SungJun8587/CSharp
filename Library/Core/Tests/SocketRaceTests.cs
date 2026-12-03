using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Core.Net;
using Xunit;

namespace Core.Tests;

public sealed class SocketRaceTests
{
    private sealed class TcpPeer : Session
    {
        protected override int OnRecv(ReadOnlySpan<byte> buffer) => buffer.Length;
    }

    private sealed class TlsPeer : TlsSession
    {
        protected override int OnRecv(ReadOnlySpan<byte> buffer) => buffer.Length;
    }

    private static async Task Race(Action send, Action close)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 4).Select(async _ =>
        {
            await start.Task;
            for (int i = 0; i < 128; i++) send();
        }).ToList();
        tasks.Add(Task.Run(async () => { await start.Task; close(); }));
        start.SetResult();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TcpSendAndDisconnect(bool zeroByte)
    {
        var options = new NetServiceOptions { ZeroByteRecv = zeroByte };
        using var server = new ServerService(new IPEndPoint(IPAddress.Loopback, 0), () => new TcpPeer(), options);
        Assert.True(server.Start());
        using var client = new ClientService(server.LocalEndPoint!, () => new TcpPeer(), options);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        byte[] data = new byte[8192];
        for (int i = 0; i < 10; i++)
        {
            Session peer = await client.ConnectAsync(timeout.Token);
            await Race(() => peer.Send(data), () => peer.Disconnect());
            Assert.False(peer.IsConnected);
            Assert.True(SpinWait.SpinUntil(() => peer.PendingSendBytes == 0, 5000));
        }
        Assert.True(await client.CloseAsync(5000));
        Assert.True(await server.CloseAsync(5000));
    }

    [Fact]
    public async Task TlsSendAndDisconnect()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var server = new TlsServerService(new IPEndPoint(IPAddress.Loopback, 0), () => new TlsPeer(), new TlsServiceOptions { ServerCertificate = cert });
        server.Start();
        using var client = new TlsClientService(server.LocalEndPoint!, () => new TlsPeer(), new TlsServiceOptions { TargetHost = "localhost", RemoteCertificateValidation = (_, remote, _, _) => remote?.GetCertHashString() == cert.GetCertHashString() });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        byte[] data = new byte[8192];
        for (int i = 0; i < 10; i++)
        {
            TlsSession peer = await client.ConnectAsync(timeout.Token);
            await Race(() => peer.Send(data), () => peer.Disconnect());
            Assert.False(peer.IsConnected);
            Assert.True(SpinWait.SpinUntil(() => peer.PendingSendBytes == 0, 5000));
        }
        Assert.True(await client.CloseAsync(5000));
        Assert.True(await server.CloseAsync(5000));
    }
}
