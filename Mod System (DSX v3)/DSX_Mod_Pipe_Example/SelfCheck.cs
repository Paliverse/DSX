using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DSX.ModSdk
{
    internal static class SelfCheck
    {
        internal static async Task RunAsync()
        {
            await FragmentedFrameIsReadExactlyAsync().ConfigureAwait(false);
            await InvalidLengthsAreRejectedAsync().ConfigureAwait(false);
            CustomTriggerKeepsReservedModeSlot();
            HapticsAudioAndEnvelopeLayouts();
            VersionedEngineLayoutsAreConstrained();
            await SpoofServerReceivesNoFrameBytesAsync().ConfigureAwait(false);
        }

        private static void HapticsAudioAndEnvelopeLayouts()
        {
            string Json(object value) => Newtonsoft.Json.JsonConvert.SerializeObject(value);

            Assert(Json(ModInstructions.HapticPreset(-1, HapticsWaveform.Square, 160, 128, 120)) ==
                   "{\"Type\":10,\"Parameters\":[-1,1,1,160,128,120]}", "The haptic preset layout changed.");
            Assert(Json(ModInstructions.HapticAudioRouting(0, 50, HapticsBand.Low)) ==
                   "{\"Type\":10,\"Parameters\":[0,2,50,1]}", "The haptic routing layout changed.");
            Assert(Json(ModInstructions.StopHaptics(1)) == "{\"Type\":10,\"Parameters\":[1,0]}",
                "The haptic stop layout changed.");
            Assert(Json(ModInstructions.PlaySound(-1, 16000, 60, new short[] { 0, 1, -2 })) ==
                   "{\"Type\":11,\"Parameters\":[-1,0,16000,60,\"AAABAP7/\"]}",
                "The sound layout or its little-endian PCM changed.");
            Assert(Json(ModInstructions.StopSound(0)) == "{\"Type\":11,\"Parameters\":[0,1]}", "The sound stop layout changed.");
            Assert(Json(ModInstructions.SetSoundVolume(0, 30)) == "{\"Type\":11,\"Parameters\":[0,2,30]}",
                "The sound volume layout changed.");

            Assert(Json(new Packet()) == "{\"Instructions\":[]}", "A packet without identity gained envelope keys.");
            Assert(Json(new Packet { ModId = "my-mod.cp2077", AppId = 1091500 }) ==
                   "{\"Instructions\":[],\"ModId\":\"my-mod.cp2077\",\"AppId\":1091500}", "The envelope keys changed.");

            Assert(DsxModClient.IsValidModId("A.z_0-9") && DsxModClient.IsValidModId(new string('a', 64)),
                "A valid ModId was refused.");
            Assert(!DsxModClient.IsValidModId("") && !DsxModClient.IsValidModId(new string('a', 65)) &&
                   !DsxModClient.IsValidModId("my mod") && !DsxModClient.IsValidModId("mod/../x") &&
                   !DsxModClient.IsValidModId("mod\u00e9"), "An invalid ModId was accepted.");
            ExpectArgument(() => ModInstructions.PlaySound(0, 16000, 60, new short[0]), "An empty sound was accepted.");
            ExpectArgument(() => ModInstructions.PlaySound(0, 16000, 60, new short[ModInstructions.MaximumSoundSamples + 1]),
                "An oversized sound was accepted.");
        }

        private static void ExpectArgument(Action action, string message)
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                return;
            }
            throw new InvalidOperationException(message);
        }

        private static void VersionedEngineLayoutsAreConstrained()
        {
            const string trayExecutable = "DSX.Engine.Tray.Windows.exe";
            string packagedRoot = Path.Combine(
                Path.GetTempPath(),
                "Packaged",
                "Engine",
                "Tray");
            EngineServerAuthenticator.ResolveManifest(
                Path.Combine(packagedRoot, trayExecutable));
            EngineServerAuthenticator.ResolveManifest(
                Path.Combine(packagedRoot, "DSX.Engine.Host.exe"));

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Assert(!string.IsNullOrWhiteSpace(localAppData),
                "The current-user Local AppData directory was unavailable.");
            string cacheRoot = Path.Combine(localAppData, "DSX", "Engine", "Tray");
            string cachedExecutable = Path.Combine(
                cacheRoot,
                "3.2.0-preview_1",
                trayExecutable);
            EngineServerAuthenticator.ResolveManifest(cachedExecutable);

            ExpectLayoutRejected(
                Path.Combine(
                    localAppData,
                    "NotDSX",
                    "Engine",
                    "Tray",
                    "3.2.0",
                    trayExecutable),
                "A versioned Engine under the wrong cache parent was admitted.");
            ExpectLayoutRejected(
                Path.Combine(cacheRoot, "3.2 release", trayExecutable),
                "A versioned Engine with an invalid deployment identity was admitted.");
            ExpectLayoutRejected(
                Path.Combine(cacheRoot, "-3.2.0", trayExecutable),
                "A versioned Engine with an untrimmed deployment identity was admitted.");
            ExpectLayoutRejected(
                Path.Combine(cacheRoot, new string('a', 97), trayExecutable),
                "A versioned Engine with an overlong deployment identity was admitted.");
            ExpectLayoutRejected(
                Path.Combine(cacheRoot, "3.2.0", "DSX.Engine.Host.exe"),
                "A non-Tray executable role was admitted from the versioned Engine cache.");
            ExpectLayoutRejected(
                Path.Combine(
                    cacheRoot,
                    "3.2.0",
                    "Main_v3_Beta",
                    "Engine",
                    "Tray",
                    trayExecutable),
                "A nested Engine/Tray cache descendant fell through to packaged admission.");
        }

        private static void ExpectLayoutRejected(string executablePath, string message)
        {
            try
            {
                EngineServerAuthenticator.ResolveManifest(executablePath);
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            throw new InvalidOperationException(message);
        }

        private static async Task FragmentedFrameIsReadExactlyAsync()
        {
            byte[] payload = Encoding.UTF8.GetBytes("{\"Instructions\":[]}");
            byte[] framed = Frame(payload);
            using (var stream = new FragmentedReadStream(framed))
            {
                byte[] actual = await PipeFraming.ReadFrameAsync(stream, CancellationToken.None)
                    .ConfigureAwait(false);
                Assert(BytesEqual(payload, actual), "Fragmented prefix/body reads changed the payload.");
            }
        }

        private static async Task InvalidLengthsAreRejectedAsync()
        {
            await ExpectInvalidLengthAsync(0).ConfigureAwait(false);
            await ExpectInvalidLengthAsync(DsxModClient.MaximumPayloadLength + 1).ConfigureAwait(false);
        }

        private static async Task ExpectInvalidLengthAsync(int length)
        {
            byte[] prefix =
            {
                (byte)length,
                (byte)(length >> 8),
                (byte)(length >> 16),
                (byte)(length >> 24)
            };
            using (var stream = new MemoryStream(prefix))
            {
                try
                {
                    await PipeFraming.ReadFrameAsync(stream, CancellationToken.None).ConfigureAwait(false);
                    throw new InvalidOperationException("An invalid frame length was accepted.");
                }
                catch (InvalidDataException)
                {
                }
            }
        }

        private static void CustomTriggerKeepsReservedModeSlot()
        {
            Instruction instruction = ModInstructions.CustomAdaptiveTrigger(
                2,
                Trigger.Left,
                CustomTriggerValueMode.PulseAB,
                new[] { 0, 101, 255, 255, 0, 0, 0 });
            object[] parameters = instruction.Parameters;
            Assert(parameters.Length == 11, "The custom trigger vector length changed.");
            Assert(Convert.ToInt32(parameters[0]) == 2, "The controller index slot changed.");
            Assert(Convert.ToInt32(parameters[1]) == (int)Trigger.Left, "The trigger slot changed.");
            Assert(Convert.ToInt32(parameters[2]) == (int)TriggerMode.CustomTriggerValue, "The trigger mode slot changed.");
            Assert(Convert.ToInt32(parameters[3]) == (int)CustomTriggerValueMode.PulseAB, "The reserved valueMode slot was overwritten.");
            Assert(Convert.ToInt32(parameters[4]) == 0 && Convert.ToInt32(parameters[5]) == 101,
                "Custom trigger values did not begin after valueMode.");
        }

        private static async Task SpoofServerReceivesNoFrameBytesAsync()
        {
            string pipeName = "DSX.Mod.v1.self-check." + Guid.NewGuid().ToString("N");
            using (var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous))
            {
                Task<int> observedBytes = ObserveFirstByteAsync(server);
                using (var client = new DsxModClient(pipeName))
                {
                    bool rejected = false;
                    try
                    {
                        await client.ConnectAsync(5000).ConfigureAwait(false);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        rejected = true;
                    }
                    Assert(rejected, "An unsigned spoof server passed Engine authentication.");
                }
                Task completed = await Task.WhenAny(observedBytes, Task.Delay(5000)).ConfigureAwait(false);
                Assert(ReferenceEquals(completed, observedBytes), "The spoof server byte check timed out.");
                Assert(await observedBytes.ConfigureAwait(false) == 0,
                    "The client wrote frame bytes before authenticating the server.");
            }
        }

        private static async Task<int> ObserveFirstByteAsync(NamedPipeServerStream server)
        {
            await server.WaitForConnectionAsync().ConfigureAwait(false);
            var oneByte = new byte[1];
            return await server.ReadAsync(oneByte, 0, 1).ConfigureAwait(false);
        }

        private static byte[] Frame(byte[] payload)
        {
            int length = payload.Length;
            var result = new byte[length + 4];
            result[0] = (byte)length;
            result[1] = (byte)(length >> 8);
            result[2] = (byte)(length >> 16);
            result[3] = (byte)(length >> 24);
            Buffer.BlockCopy(payload, 0, result, 4, length);
            return result;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
                return false;
            for (int index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                    return false;
            }
            return true;
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private sealed class FragmentedReadStream : MemoryStream
        {
            internal FragmentedReadStream(byte[] buffer) : base(buffer, false)
            {
            }

            public override Task<int> ReadAsync(
                byte[] buffer,
                int offset,
                int count,
                CancellationToken cancellationToken) =>
                base.ReadAsync(buffer, offset, Math.Min(1, count), cancellationToken);
        }
    }
}
