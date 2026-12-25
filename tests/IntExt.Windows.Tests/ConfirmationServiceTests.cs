using System.Security.Cryptography;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Service;
using IntExt.Service.Blacklists;
using IntExt.Service.Ipc;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntExt.Windows.Tests;

/// <summary>La parte della conferma che sta su disco: approvazioni, chiave del PIN e righe nel registro delle azioni.</summary>
public sealed class ConfirmationServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intex-confirm-").FullName;
    private readonly DataPaths _paths;
    private readonly ActionRecorder _actions;
    private readonly ShieldStore _shield;
    private readonly ConfirmationService _service;

    public ConfirmationServiceTests()
    {
        _paths = new DataPaths(_dir);
        _actions = new ActionRecorder(_paths, [], NullLogger<ActionRecorder>.Instance);
        _shield = new ShieldStore(_paths, new BlacklistMatcher(), NullLogger<ShieldStore>.Instance);
        _service = NewService();
        _service.Start();
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private ConfirmationService NewService() =>
        new(_paths, _shield, _actions, NullLogger<ConfirmationService>.Instance);

    private static byte[] NewKey()
    {
        using var rsa = RSA.Create(2048);
        return rsa.ExportSubjectPublicKeyInfo();
    }

    private string Nonce() =>
        _service.Prepare(new IpcRequest(IpcRequestKind.PrepareConfirmation) { Planned = [new IpcRequest(IpcRequestKind.Shutdown)] }).Confirmation!.Nonce!;

    private IpcResponse Confirm(string nonce) => _service.Confirm(new IpcRequest(IpcRequestKind.ConfirmAction, Text: nonce));

    private void Approve(byte[]? key)
    {
        var nonce = Nonce();
        ConfirmationFiles.Approve(_paths, nonce, key);
        Assert.True(Confirm(nonce).Ok);
        Assert.True(_service.TryUse(new IpcRequest(IpcRequestKind.Shutdown)));
    }

    [Fact]
    public void The_key_is_registered_with_the_confirmation_of_a_pending_request_and_logged()
    {
        var first = NewKey();
        Approve(first);
        Assert.Equal(first, ConfirmationFiles.ReadKey(_paths));
        Approve(first); // la stessa chiave: niente da scrivere
        Approve(null);
        var second = NewKey();
        Assert.Null(_service.KeyChangedAt); // la prima registrazione non è un cambio
        Approve(second);
        Assert.Equal(second, ConfirmationFiles.ReadKey(_paths));

        Assert.Equal(["PIN di Windows per le conferme cambiato", "PIN di Windows registrato per le conferme"], _actions.Read().Select(e => e.Action));
        Assert.All(_actions.Read(), e => Assert.Null(e.Error));

        // Il cambio resta da notificare anche dopo un riavvio del servizio.
        Assert.NotNull(_service.KeyChangedAt);
        var restarted = NewService();
        restarted.Start();
        Assert.Equal(_service.KeyChangedAt, restarted.KeyChangedAt);
    }

    [Fact]
    public void Turning_off_a_list_needs_the_pin_only_while_it_protects_more()
    {
        var off = new IpcRequest(IpcRequestKind.SetListPolicy, Text: "firehol") { Mode = ListMode.Off };
        Assert.False(_service.TryUse(off));
        Assert.NotNull(_service.Prepare(new IpcRequest(IpcRequestKind.PrepareConfirmation) { Planned = [off] }).Confirmation!.Nonce);
        _shield.Settings.Set("firehol", ListMode.Off, false);
        Assert.True(_service.TryUse(off));
        Assert.False(_service.TryUse(new IpcRequest(IpcRequestKind.Allow, "45.80.1.2")));
    }

    [Fact]
    public void A_key_without_a_pending_request_is_not_registered()
    {
        var nonce = new string('a', 64);
        ConfirmationFiles.Approve(_paths, nonce, NewKey());
        Assert.False(Confirm(nonce).Ok);
        Assert.Null(ConfirmationFiles.ReadKey(_paths));

        var refused = Assert.Single(_actions.Read());
        Assert.Equal("Conferma rifiutata", refused.Action);
        Assert.NotNull(refused.Error);
    }

    [Fact]
    public void An_unsuitable_key_does_not_stop_the_approval()
    {
        Approve([1, 2, 3]);
        Assert.Null(ConfirmationFiles.ReadKey(_paths));
        Assert.Empty(_actions.Read());
    }

    [Fact]
    public void Unused_approvals_go_away_when_the_service_starts()
    {
        ConfirmationFiles.Approve(_paths, new string('b', 64), null);
        var folder = Path.Combine(_dir, "confirm");
        Assert.Single(Directory.GetFiles(folder));
        NewService().Start();
        Assert.Empty(Directory.GetFiles(folder));
    }
}
