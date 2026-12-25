using System.Security.Cryptography;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Core.Security;
using IntExt.Core.SystemServices;

namespace IntExt.Core.Tests;

public sealed class ConfirmationGateTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly IpcRequest Exit = new(IpcRequestKind.Shutdown);
    private static readonly IpcRequest AllowBad = new(IpcRequestKind.Allow, "45.80.1.1");

    /// <summary>Una lista con il blocco automatico e preventivo, una con il solo avviso (la scelta iniziale di tutte).</summary>
    private static readonly ShieldSettings Lists = new([new ListPolicy("forte", ListMode.AutoBlock, true)]);

    private readonly RSA _pin = RSA.Create(2048);
    private readonly HashSet<string> _approved = [];
    private byte[]? _key;

    public ConfirmationGateTests() => _key = _pin.ExportSubjectPublicKeyInfo();
    public void Dispose() => _pin.Dispose();

    private ConfirmationGate Gate() => new(r => SensitiveActions.NeedConfirmation(r, Lists.For), () => _key, _approved.Remove);

    private byte[] Sign(string nonce, RSA? with = null) =>
        (with ?? _pin).SignData(ConfirmationGate.Payload(nonce), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    [Fact]
    public void Only_the_chosen_actions_need_the_pin()
    {
        static bool Needs(IpcRequest r) => SensitiveActions.NeedConfirmation(r, Lists.For);
        IpcRequest Service(ServiceAction a) => new(IpcRequestKind.ControlService, Text: "Spooler") { ServiceAction = a };
        IpcRequest Mode(ServiceStartMode m) => new(IpcRequestKind.SetServiceStartMode, Text: "Spooler") { StartMode = m };

        Assert.True(Needs(Exit));
        Assert.True(Needs(AllowBad));
        Assert.True(Needs(Service(ServiceAction.Stop)));
        Assert.True(Needs(Service(ServiceAction.Restart)));
        Assert.True(Needs(Mode(ServiceStartMode.Disabled)));

        Assert.True(Needs(new IpcRequest(IpcRequestKind.Allow, "45.80.1.2"))); // anche se nessuna lista lo segnala
        Assert.False(Needs(new IpcRequest(IpcRequestKind.Block, "45.80.1.1")));
        Assert.False(Needs(Service(ServiceAction.Start)));
        Assert.False(Needs(Mode(ServiceStartMode.Manual)));
        Assert.All(Enum.GetValues<IpcRequestKind>().Where(PipeClientPolicy.IsReadOnly), k => Assert.False(Needs(new IpcRequest(k))));
    }

    [Theory]
    [InlineData("forte", ListMode.Off, false, true)]
    [InlineData("forte", ListMode.Off, true, true)] // una lista spenta non ha il blocco preventivo, anche se il comando lo dice
    [InlineData("forte", ListMode.Alert, true, true)]
    [InlineData("forte", ListMode.AutoBlock, false, true)]
    [InlineData("forte", ListMode.AutoBlock, true, false)] // niente di nuovo
    [InlineData("altra", ListMode.Off, false, true)]
    [InlineData("altra", ListMode.Note, false, true)]
    [InlineData("altra", ListMode.Note, true, true)]
    [InlineData("altra", ListMode.Alert, false, false)]
    [InlineData("altra", ListMode.Alert, true, false)]
    [InlineData("altra", ListMode.AutoBlock, false, false)]
    public void Only_a_weaker_choice_for_a_list_needs_the_pin(string list, ListMode mode, bool preventive, bool needed) =>
        Assert.Equal(needed, SensitiveActions.NeedConfirmation(
            new IpcRequest(IpcRequestKind.SetListPolicy, Text: list) { Mode = mode, Enabled = preventive }, Lists.For));

    [Fact]
    public void Signed_command_passes_once()
    {
        var gate = Gate();
        Assert.False(gate.TryUse(Exit, Now));
        var c = gate.Prepare([Exit], Now);
        Assert.True(c.HasKey);
        Assert.False(gate.TryUse(Exit, Now)); // preparare non basta
        Assert.Null(gate.Confirm(c.Nonce, Sign(c.Nonce!), Now));
        Assert.False(gate.TryUse(AllowBad, Now)); // vale solo per il comando confermato
        Assert.True(gate.TryUse(Exit, Now));
        Assert.False(gate.TryUse(Exit, Now));
    }

    [Fact]
    public void Many_commands_ask_only_once()
    {
        var gate = Gate();
        var start = new IpcRequest(IpcRequestKind.ControlService, Text: "Spooler") { ServiceAction = ServiceAction.Start };
        var c = gate.Prepare([AllowBad, Exit, start], Now);
        Assert.Null(gate.Confirm(c.Nonce, Sign(c.Nonce!), Now));
        Assert.Null(gate.Prepare([AllowBad], Now).Nonce); // già confermato: niente seconda finestra
        Assert.True(gate.TryUse(AllowBad, Now));
        Assert.True(gate.TryUse(Exit, Now));
        Assert.Null(gate.Prepare([start], Now).Nonce);
    }

    [Fact]
    public void The_command_survives_the_trip_through_the_pipe()
    {
        var gate = Gate();
        var stop = new IpcRequest(IpcRequestKind.ControlService, Text: "Spooler") { ServiceAction = ServiceAction.Stop };
        var prepare = IpcProtocol.Deserialize<IpcRequest>(IpcProtocol.Serialize(new IpcRequest(IpcRequestKind.PrepareConfirmation) { Planned = [stop] }));
        var c = gate.Prepare(prepare.Planned, Now);
        var confirm = IpcProtocol.Deserialize<IpcRequest>(IpcProtocol.Serialize(
            new IpcRequest(IpcRequestKind.ConfirmAction, Text: c.Nonce) { Signature = Sign(c.Nonce!) }));
        Assert.Null(gate.Confirm(confirm.Text, confirm.Signature, Now));
        Assert.True(gate.TryUse(IpcProtocol.Deserialize<IpcRequest>(IpcProtocol.Serialize(stop)), Now));
    }

    [Fact]
    public void Wrong_signature_burns_the_challenge()
    {
        var gate = Gate();
        using var other = RSA.Create(2048);
        var c = gate.Prepare([Exit], Now);
        Assert.NotNull(gate.Confirm(c.Nonce, Sign(c.Nonce!, other), Now));
        Assert.NotNull(gate.Confirm(c.Nonce, Sign(c.Nonce!), Now));
        Assert.False(gate.TryUse(Exit, Now));

        var first = gate.Prepare([Exit], Now);
        var second = gate.Prepare([Exit], Now);
        Assert.NotNull(gate.Confirm(second.Nonce, Sign(first.Nonce!), Now)); // firma di un'altra richiesta
    }

    [Fact]
    public void Challenge_and_confirmation_expire()
    {
        var gate = Gate();
        var c = gate.Prepare([Exit], Now);
        Assert.NotNull(gate.Confirm(c.Nonce, Sign(c.Nonce!), Now + ConfirmationGate.AnswerWithin));
        c = gate.Prepare([Exit], Now);
        Assert.Null(gate.Confirm(c.Nonce, Sign(c.Nonce!), Now));
        Assert.False(gate.TryUse(Exit, Now + ConfirmationGate.UseWithin));
    }

    [Fact]
    public void Without_a_signature_only_an_administrator_can_confirm()
    {
        var gate = Gate();
        var c = gate.Prepare([Exit], Now);
        Assert.NotNull(gate.Confirm(c.Nonce, null, Now));
        c = gate.Prepare([Exit], Now);
        _approved.Add(c.Nonce!);
        Assert.Null(gate.Confirm(c.Nonce, null, Now));
        Assert.Empty(_approved);
        Assert.True(gate.TryUse(Exit, Now));
    }

    [Fact]
    public void Without_a_registered_key_no_signature_is_accepted()
    {
        _key = null;
        var gate = Gate();
        var c = gate.Prepare([Exit], Now);
        Assert.False(c.HasKey);
        Assert.NotNull(gate.Confirm(c.Nonce, Sign(c.Nonce!), Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("..\\..\\confirm-key")]
    [InlineData("ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    public void Nonce_is_never_a_path(string? text) => Assert.False(ConfirmationGate.IsNonce(text));

    [Fact]
    public void Weak_or_broken_keys_are_refused()
    {
        using var weak = RSA.Create(1024);
        Assert.NotNull(ConfirmationGate.KeyProblem(weak.ExportSubjectPublicKeyInfo()));
        Assert.NotNull(ConfirmationGate.KeyProblem([1, 2, 3]));
        Assert.NotNull(ConfirmationGate.KeyProblem(null));
        Assert.Null(ConfirmationGate.KeyProblem(_key));
    }
}
