using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace DSX.ModSdk
{
    public sealed class DsxModClient : IDisposable
    {
        public const string PipeName = "DSX.Mod.v1";
        public const int MaximumPayloadLength = 65507;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            MaxDepth = 16,
            DateParseHandling = DateParseHandling.None,
            MissingMemberHandling = MissingMemberHandling.Ignore
        };

        private readonly string _pipeName;
        private readonly SemaphoreSlim _ioGate = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _disposeCancellation = new CancellationTokenSource();
        private NamedPipeClientStream _pipe;
        private AuthenticatedEngine _engine;
        private int _disposed;

        public DsxModClient() : this(PipeName)
        {
        }

        internal DsxModClient(string pipeName)
        {
            if (string.IsNullOrWhiteSpace(pipeName))
                throw new ArgumentException("A pipe name is required.", nameof(pipeName));
            _pipeName = pipeName;
        }

        private string _modId;

        // Sent with every packet. Up to 64 characters of A-Z, a-z, 0-9, '.', '_' and '-'; null sends none.
        public string ModId
        {
            get => _modId;
            set
            {
                if (value != null && !IsValidModId(value))
                    throw new ArgumentException(
                        "ModId must be 1-64 characters of A-Z, a-z, 0-9, '.', '_' or '-'.", nameof(value));
                _modId = value;
            }
        }

        // The game's Steam app id, sent with every packet. Haptics audio routing needs it; null sends none.
        public uint? AppId { get; set; }

        internal static bool IsValidModId(string value)
        {
            if (value.Length < 1 || value.Length > 64)
                return false;
            foreach (char character in value)
            {
                if (!(character >= 'A' && character <= 'Z' || character >= 'a' && character <= 'z' ||
                      character >= '0' && character <= '9' || character == '.' || character == '_' || character == '-'))
                    return false;
            }
            return true;
        }

        public bool IsConnected
        {
            get
            {
                NamedPipeClientStream pipe = _pipe;
                if (pipe == null || Volatile.Read(ref _disposed) != 0)
                    return false;
                try
                {
                    return pipe.IsConnected;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }
        }

        public void Connect(int timeoutMilliseconds = 5000) =>
            ConnectAsync(timeoutMilliseconds, CancellationToken.None).GetAwaiter().GetResult();

        public async Task ConnectAsync(int timeoutMilliseconds = 5000, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            if (timeoutMilliseconds < 0)
                throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));

            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCancellation.Token))
            {
                await _ioGate.WaitAsync(linked.Token).ConfigureAwait(false);
                try
                {
                    EnsureNotConnected();
                    var pipe = CreatePipe();
                    try
                    {
                        await pipe.ConnectAsync(timeoutMilliseconds, linked.Token).ConfigureAwait(false);
                        linked.Token.ThrowIfCancellationRequested();
                        AuthenticateAndAdopt(pipe, linked.Token);
                    }
                    catch
                    {
                        pipe.Dispose();
                        throw;
                    }
                }
                finally
                {
                    _ioGate.Release();
                }
            }
        }

        public async Task<ServerResponse> SendInstructionsAsync(
            IEnumerable<Instruction> instructions,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (instructions == null)
                throw new ArgumentNullException(nameof(instructions));

            Instruction[] instructionArray = instructions.ToArray();
            ValidateInstructions(instructionArray);
            byte[] payload = StrictUtf8.GetBytes(JsonConvert.SerializeObject(
                new Packet { Instructions = instructionArray, ModId = _modId, AppId = AppId },
                Formatting.None,
                JsonSettings));
            PipeFraming.ValidateLength(payload.Length);

            ThrowIfDisposed();
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCancellation.Token))
            {
                await _ioGate.WaitAsync(linked.Token).ConfigureAwait(false);
                try
                {
                    ThrowIfDisposed();
                    NamedPipeClientStream pipe = _pipe;
                    AuthenticatedEngine engine = _engine;
                    if (pipe == null || engine == null || !pipe.IsConnected)
                        throw new InvalidOperationException("Connect to DSX before sending instructions.");

                    engine.DemandStillConnected(pipe.SafePipeHandle);
                    using (var operation = CancellationTokenSource.CreateLinkedTokenSource(
                        linked.Token,
                        engine.ProcessExitCancellationToken))
                    {
                        await PipeFraming.WriteFrameAsync(pipe, payload, operation.Token).ConfigureAwait(false);
                        byte[] responseBytes = await PipeFraming.ReadFrameAsync(pipe, operation.Token).ConfigureAwait(false);
                        string responseJson = StrictUtf8.GetString(responseBytes);
                        ServerResponse response = JsonConvert.DeserializeObject<ServerResponse>(responseJson, JsonSettings);
                        if (response == null)
                            throw new InvalidDataException("DSX returned an empty JSON response.");
                        return response;
                    }
                }
                catch
                {
                    Disconnect();
                    throw;
                }
                finally
                {
                    _ioGate.Release();
                }
            }
        }

        public Task<ServerResponse> GetDsxStatusAsync(CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.GetDsxStatus() }, cancellationToken);

        public Task<ServerResponse> SetAdaptiveTriggerAsync(
            int controllerIndex,
            Trigger trigger,
            TriggerMode mode,
            IEnumerable<int> modeParameters,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(
                new[] { ModInstructions.AdaptiveTrigger(controllerIndex, trigger, mode, modeParameters) },
                cancellationToken);

        public Task<ServerResponse> SetCustomAdaptiveTriggerAsync(
            int controllerIndex,
            Trigger trigger,
            CustomTriggerValueMode valueMode,
            IEnumerable<int> values,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(
                new[] { ModInstructions.CustomAdaptiveTrigger(controllerIndex, trigger, valueMode, values) },
                cancellationToken);

        public Task<ServerResponse> SetRgbAsync(
            int controllerIndex,
            int red,
            int green,
            int blue,
            int brightness,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(
                new[] { ModInstructions.Rgb(controllerIndex, red, green, blue, brightness) },
                cancellationToken);

        public Task<ServerResponse> SetPlayerLedAsync(
            int controllerIndex,
            PlayerLEDMode mode,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.PlayerLed(controllerIndex, mode) }, cancellationToken);

        public Task<ServerResponse> SetMicLedAsync(
            int controllerIndex,
            MicLEDMode mode,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.MicLed(controllerIndex, mode) }, cancellationToken);

        public Task<ServerResponse> SetTriggerThresholdAsync(
            int controllerIndex,
            Trigger trigger,
            int threshold,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.TriggerThreshold(controllerIndex, trigger, threshold) }, cancellationToken);

        public Task<ServerResponse> SetInputModeAsync(
            int controllerIndex,
            ModInput input,
            int mode,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.ToMode(controllerIndex, input, mode) }, cancellationToken);

        public Task<ServerResponse> RumbleAsync(
            int controllerIndex,
            int largeMotor,
            int smallMotor,
            int durationMilliseconds = 1000,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(
                new[] { ModInstructions.Rumble(controllerIndex, largeMotor, smallMotor, durationMilliseconds) },
                cancellationToken);

        public Task<ServerResponse> ResetToUserSettingsAsync(
            int controllerIndex,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.ResetToUserSettings(controllerIndex) }, cancellationToken);

        // Haptics and Audio run while the user leaves their switches on in DSX (Settings > Networking > Mod system);
        // otherwise the reply lists DisabledByUser.
        public Task<ServerResponse> PlayHapticPresetAsync(
            int controllerIndex,
            HapticsWaveform waveform,
            int frequencyHz,
            int intensity,
            int durationMilliseconds = 200,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(
                new[] { ModInstructions.HapticPreset(controllerIndex, waveform, frequencyHz, intensity, durationMilliseconds) },
                cancellationToken);

        public Task<ServerResponse> RouteGameAudioToHapticsAsync(
            int controllerIndex,
            int gainPercent,
            HapticsBand band,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(
                new[] { ModInstructions.HapticAudioRouting(controllerIndex, gainPercent, band) },
                cancellationToken);

        public Task<ServerResponse> StopHapticsAsync(
            int controllerIndex,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.StopHaptics(controllerIndex) }, cancellationToken);

        public Task<ServerResponse> PlaySoundAsync(
            int controllerIndex,
            int sampleRate,
            int volume,
            short[] samples,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(
                new[] { ModInstructions.PlaySound(controllerIndex, sampleRate, volume, samples) },
                cancellationToken);

        public Task<ServerResponse> StopSoundAsync(
            int controllerIndex,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.StopSound(controllerIndex) }, cancellationToken);

        public Task<ServerResponse> SetSoundVolumeAsync(
            int controllerIndex,
            int volume,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            SendInstructionsAsync(new[] { ModInstructions.SetSoundVolume(controllerIndex, volume) }, cancellationToken);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _disposeCancellation.Cancel();
            _ioGate.Wait();
            try
            {
                Disconnect();
            }
            finally
            {
                _ioGate.Release();
                _disposeCancellation.Dispose();
            }
        }

        private NamedPipeClientStream CreatePipe() => new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);

        private void AuthenticateAndAdopt(NamedPipeClientStream pipe, CancellationToken cancellationToken)
        {
            AuthenticatedEngine engine = EngineServerAuthenticator.Authenticate(pipe.SafePipeHandle);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                pipe.ReadMode = PipeTransmissionMode.Byte;
                _engine = engine;
                _pipe = pipe;
            }
            catch
            {
                engine.Dispose();
                throw;
            }
        }

        private void Disconnect()
        {
            NamedPipeClientStream pipe = Interlocked.Exchange(ref _pipe, null);
            AuthenticatedEngine engine = Interlocked.Exchange(ref _engine, null);
            if (pipe != null)
                pipe.Dispose();
            if (engine != null)
                engine.Dispose();
        }

        private void EnsureNotConnected()
        {
            if (_pipe != null)
                throw new InvalidOperationException("This client is already connected.");
        }

        private static void ValidateInstructions(Instruction[] instructions)
        {
            if (instructions.Length > 128)
                throw new ArgumentException("A request cannot contain more than 128 instructions.", nameof(instructions));
            for (int index = 0; index < instructions.Length; index++)
            {
                Instruction instruction = instructions[index];
                if (instruction == null)
                    throw new ArgumentException("Instructions cannot contain null elements.", nameof(instructions));
                if (instruction.Parameters != null && instruction.Parameters.Length > 64)
                    throw new ArgumentException("An instruction cannot contain more than 64 parameters.", nameof(instructions));
            }
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(DsxModClient));
        }
    }

    public static class ModInstructions
    {
        public static Instruction GetDsxStatus() => Create(InstructionType.GetDSXStatus);

        public static Instruction AdaptiveTrigger(
            int controllerIndex,
            Trigger trigger,
            TriggerMode mode,
            IEnumerable<int> modeParameters)
        {
            if (modeParameters == null)
                throw new ArgumentNullException(nameof(modeParameters));
            return Create(
                InstructionType.TriggerUpdate,
                Combine(new object[] { controllerIndex, trigger, mode }, modeParameters));
        }

        public static Instruction CustomAdaptiveTrigger(
            int controllerIndex,
            Trigger trigger,
            CustomTriggerValueMode valueMode,
            IEnumerable<int> values)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));
            return Create(
                InstructionType.TriggerUpdate,
                Combine(
                    new object[] { controllerIndex, trigger, TriggerMode.CustomTriggerValue, valueMode },
                    values));
        }

        public static Instruction Rgb(int controllerIndex, int red, int green, int blue, int brightness) =>
            Create(InstructionType.RGBUpdate, controllerIndex, red, green, blue, brightness);

        public static Instruction PlayerLed(int controllerIndex, PlayerLEDMode mode) =>
            Create(InstructionType.PlayerLEDNewRevision, controllerIndex, mode);

        public static Instruction MicLed(int controllerIndex, MicLEDMode mode) =>
            Create(InstructionType.MicLED, controllerIndex, mode);

        public static Instruction ResetToUserSettings(int controllerIndex) =>
            Create(InstructionType.ResetToUserSettings, controllerIndex);

        // Trigger.Invalid (0) resets both thresholds; the threshold is not needed for it.
        public static Instruction TriggerThreshold(int controllerIndex, Trigger trigger, int threshold) =>
            Create(InstructionType.TriggerThreshold, controllerIndex, trigger, threshold);

        public static Instruction ToMode(int controllerIndex, ModInput input, int mode) =>
            Create(InstructionType.ToMode, controllerIndex, input, mode);

        // Motors 0-255, duration 1-5000 ms; (i, 0, 0) stops. DSX rejects motor changes closer than 20 ms (RateLimited).
        public static Instruction Rumble(int controllerIndex, int largeMotor, int smallMotor, int durationMilliseconds = 1000) =>
            Create(InstructionType.Rumble, controllerIndex, largeMotor, smallMotor, durationMilliseconds);

        public const int MaximumSoundSamples = 16384;

        // Waveform on the haptic actuators. Frequency 20-500 Hz (noise ignores it), intensity 0-255 (255 = the user's
        // own haptics strength; 0 stops the preset), duration 1-5000 ms.
        public static Instruction HapticPreset(
            int controllerIndex,
            HapticsWaveform waveform,
            int frequencyHz,
            int intensity,
            int durationMilliseconds = 200) =>
            Create(InstructionType.Haptics, controllerIndex, 1, waveform, frequencyHz, intensity, durationMilliseconds);

        // Drives the haptics from the game's own audio (the process DSX knows for AppId). Gain 1-100 % of the user's
        // haptics strength. DSX accepts one routing change per second per controller.
        public static Instruction HapticAudioRouting(int controllerIndex, int gainPercent, HapticsBand band) =>
            Create(InstructionType.Haptics, controllerIndex, 2, gainPercent, band);

        // Ends this controller's mod haptics (preset and routing). Always allowed.
        public static Instruction StopHaptics(int controllerIndex) =>
            Create(InstructionType.Haptics, controllerIndex, 0);

        // Plays mono signed 16-bit samples on the controller speaker: sample rate 8000-48000 Hz, volume 0-100, at
        // most 16,384 samples (about 1 s at 16 kHz). A new sound replaces the one playing; sounds do not loop.
        public static Instruction PlaySound(int controllerIndex, int sampleRate, int volume, short[] samples)
        {
            if (samples == null)
                throw new ArgumentNullException(nameof(samples));
            if (samples.Length < 1 || samples.Length > MaximumSoundSamples)
                throw new ArgumentException("A sound must contain 1 to 16,384 samples.", nameof(samples));
            var bytes = new byte[samples.Length * 2];
            for (int index = 0; index < samples.Length; index++)
            {
                bytes[index * 2] = (byte)samples[index];
                bytes[index * 2 + 1] = (byte)(samples[index] >> 8);
            }
            return Create(InstructionType.Audio, controllerIndex, AudioAction.Play, sampleRate, volume, Convert.ToBase64String(bytes));
        }

        public static Instruction StopSound(int controllerIndex) =>
            Create(InstructionType.Audio, controllerIndex, AudioAction.Stop);

        // Volume 0-100 of the sound that is playing now.
        public static Instruction SetSoundVolume(int controllerIndex, int volume) =>
            Create(InstructionType.Audio, controllerIndex, AudioAction.Volume, volume);

        private static Instruction Create(InstructionType type, params object[] parameters) => new Instruction
        {
            Type = type,
            Parameters = parameters ?? Array.Empty<object>()
        };

        private static object[] Combine(object[] prefix, IEnumerable<int> suffix)
        {
            int[] values = suffix.ToArray();
            if (prefix.Length + values.Length > 64)
                throw new ArgumentException("An instruction cannot contain more than 64 parameters.", nameof(suffix));
            var result = new object[prefix.Length + values.Length];
            Array.Copy(prefix, result, prefix.Length);
            for (int index = 0; index < values.Length; index++)
                result[prefix.Length + index] = values[index];
            return result;
        }
    }

    internal static class PipeFraming
    {
        internal static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken cancellationToken)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            ValidateLength(payload.Length);

            int length = payload.Length;
            var prefix = new[]
            {
                (byte)length,
                (byte)(length >> 8),
                (byte)(length >> 16),
                (byte)(length >> 24)
            };
            await stream.WriteAsync(prefix, 0, prefix.Length, cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(payload, 0, payload.Length, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<byte[]> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            var prefix = new byte[4];
            await ReadExactlyAsync(stream, prefix, cancellationToken).ConfigureAwait(false);
            int length = prefix[0] |
                         prefix[1] << 8 |
                         prefix[2] << 16 |
                         prefix[3] << 24;
            ValidateLength(length);
            var payload = new byte[length];
            await ReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false);
            return payload;
        }

        internal static void ValidateLength(int length)
        {
            if (length < 1 || length > DsxModClient.MaximumPayloadLength)
                throw new InvalidDataException(
                    "A DSX.Mod.v1 payload must contain between 1 and 65,507 bytes.");
        }

        private static async Task ReadExactlyAsync(
            Stream stream,
            byte[] buffer,
            CancellationToken cancellationToken)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int read = await stream.ReadAsync(
                    buffer,
                    offset,
                    buffer.Length - offset,
                    cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    throw new EndOfStreamException("The DSX.Mod.v1 frame ended before its declared length.");
                offset += read;
            }
        }
    }
}
