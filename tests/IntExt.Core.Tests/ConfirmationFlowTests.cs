using System.Security.Cryptography;
using IntExt.Core.Ipc;
using IntExt.Core.Security;

namespace IntExt.Core.Tests;

/// <summary>Il percorso dell'app con il vero <see cref="ConfirmationGate"/> e una finta Windows Hello.</summary>
public sealed class ConfirmationFlowTests : IDisposable
{
    private static readonly IpcRequest Exit = new(IpcRequestKind.Shutdown);
    private readonly Pc _pc = new();
    public void Dispose() => _pc.Dispose();

    private async Task<(string? Error, bool Executed)> ExitAsync()
    {
        var error = await ConfirmationFlow.RunAsync(_pc, [Exit]);
        return (error, _pc.Gate.TryUse(Exit, DateTimeOffset.Now));
    }

    [Fact]
    public async Task First_time_registers_the_key_then_the_pin_is_enough()
    {
        Assert.Equal((null, true), await ExitAsync());
        Assert.Equal((1, 1), (_pc.Pins, _pc.Consents));
        Assert.Equal((null, true), await ExitAsync());
        Assert.Equal((2, 1), (_pc.Pins, _pc.Consents));
    }

    [Fact]
    public async Task Refused_consent_after_a_pin_reset_does_not_lock_the_confirmation()
    {
        await ExitAsync();
        _pc.ResetPin();
        _pc.ConsentGiven = false;
        Assert.Equal((ConfirmationFlow.Cancelled, false), await ExitAsync()); // chiave nuova sul PC, vecchia nel servizio
        Assert.Equal((ConfirmationFlow.Cancelled, false), await ExitAsync());
        _pc.ConsentGiven = true;
        var pins = _pc.Pins;
        Assert.Equal((null, true), await ExitAsync());
        Assert.Equal(pins + 1, _pc.Pins); // un solo PIN anche mentre si registra di nuovo la chiave
        var consents = _pc.Consents;
        Assert.Equal((null, true), await ExitAsync());
        Assert.Equal(consents, _pc.Consents); // di nuovo a posto: basta il PIN
    }

    [Fact]
    public async Task Failed_signature_keeps_the_key_and_asks_the_administrator()
    {
        await ExitAsync();
        _pc.SignFails = true;
        Assert.Equal((null, true), await ExitAsync());
        Assert.Equal(1, _pc.KeysCreated);
        _pc.SignFails = false;
        var consents = _pc.Consents;
        Assert.Equal((null, true), await ExitAsync());
        Assert.Equal(consents, _pc.Consents);
    }

    [Fact]
    public async Task Approval_counts_even_if_the_key_is_not_saved()
    {
        _pc.KeySaved = false;
        Assert.Equal((null, true), await ExitAsync());
        _pc.KeySaved = true;
        Assert.Equal((null, true), await ExitAsync());
        Assert.NotNull(_pc.Registered);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_the_pin_window_the_administrator_is_enough(bool supported)
    {
        _pc.Hello = supported;
        _pc.CreateFails = true;
        Assert.Equal((null, true), await ExitAsync());
        Assert.Equal(1, _pc.Consents);
    }

    [Fact]
    public async Task Cancelled_pin_changes_nothing()
    {
        _pc.PinCancelled = true;
        Assert.Equal((ConfirmationFlow.Cancelled, false), await ExitAsync());
        _pc.PinCancelled = false;
        await ExitAsync();
        _pc.PinCancelled = true;
        Assert.Equal((ConfirmationFlow.Cancelled, false), await ExitAsync());
        Assert.Equal(1, _pc.Consents);
    }

    [Fact]
    public async Task Nothing_is_asked_when_not_needed_or_when_the_service_is_down()
    {
        Assert.Null(await ConfirmationFlow.RunAsync(_pc, [new IpcRequest(IpcRequestKind.Block, "45.80.1.1")]));
        _pc.ServiceDown = true;
        Assert.Null(await ConfirmationFlow.RunAsync(_pc, [Exit]));
        Assert.Equal((0, 0), (_pc.Pins, _pc.Consents));
    }

    private sealed class Pc : IConfirmationSteps, IDisposable
    {
        private readonly HashSet<string> _approved = [];
        private RSA? _key;

        public Pc() => Gate = new ConfirmationGate(r => SensitiveActions.NeedConfirmation(r, IntExt.Core.Blacklists.ShieldSettings.Default), () => Registered, _approved.Remove);

        public ConfirmationGate Gate { get; }
        public byte[]? Registered { get; private set; }
        public bool Hello { get; set; } = true;
        public bool ConsentGiven { get; set; } = true;
        public bool KeySaved { get; set; } = true;
        public bool SignFails { get; set; }
        public bool CreateFails { get; set; }
        public bool PinCancelled { get; set; }
        public bool ServiceDown { get; set; }
        public int Pins { get; private set; }
        public int Consents { get; private set; }
        public int KeysCreated { get; private set; }

        public void ResetPin() => _key = null;
        public void Dispose() => _key?.Dispose();

        /// <summary>Come ConfirmationService.</summary>
        public Task<IpcResponse?> SendAsync(IpcRequest r)
        {
            if (ServiceDown) return Task.FromResult<IpcResponse?>(null);
            if (r.Kind == IpcRequestKind.PrepareConfirmation)
                return Task.FromResult<IpcResponse?>(IpcResponse.Success() with { Confirmation = Gate.Prepare(r.Planned, DateTimeOffset.Now) });
            var error = Gate.Confirm(r.Text, r.Signature, DateTimeOffset.Now);
            return Task.FromResult<IpcResponse?>(error is null
                ? IpcResponse.Success()
                : IpcResponse.Failure(error) with { SignatureRefused = r.Signature is not null && error == ConfirmationGate.Invalid ? true : null });
        }

        public Task<bool> HelloAvailableAsync() => Task.FromResult(Hello);

        public Task<HelloResult> SignAsync(string nonce)
        {
            if (_key is null) return Task.FromResult(new HelloResult(HelloStatus.NoKey));
            if (SignFails) return Task.FromResult(new HelloResult(HelloStatus.Failed));
            if (PinCancelled) return Task.FromResult(new HelloResult(HelloStatus.Cancelled));
            Pins++;
            return Task.FromResult(new HelloResult(HelloStatus.Done,
                _key.SignData(ConfirmationGate.Payload(nonce), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
        }

        public Task<HelloResult> CreateKeyAsync()
        {
            if (CreateFails) return Task.FromResult(new HelloResult(HelloStatus.Failed));
            if (PinCancelled) return Task.FromResult(new HelloResult(HelloStatus.Cancelled));
            Pins++;
            KeysCreated++;
            _key?.Dispose();
            _key = RSA.Create(2048);
            return Task.FromResult(new HelloResult(HelloStatus.Done, _key.ExportSubjectPublicKeyInfo()));
        }

        public Task<byte[]?> CurrentKeyAsync() => Task.FromResult(_key?.ExportSubjectPublicKeyInfo());

        public Task<bool> ApproveAsAdministratorAsync(string nonce, byte[]? key)
        {
            if (!ConsentGiven) return Task.FromResult(false);
            Consents++;
            _approved.Add(nonce);
            if (key is not null && KeySaved) Registered = key;
            return Task.FromResult(true);
        }
    }
}
