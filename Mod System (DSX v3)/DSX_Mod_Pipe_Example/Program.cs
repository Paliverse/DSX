using System;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace DSX.ModSdk
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                return MainAsync(args).GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception.Message);
                return 1;
            }
        }

        private static async Task<int> MainAsync(string[] args)
        {
            if (args.Length == 1 && string.Equals(args[0], "--self-check", StringComparison.Ordinal))
            {
                await SelfCheck.RunAsync().ConfigureAwait(false);
                Console.WriteLine("DSX.Mod.v1 self-check passed.");
                return 0;
            }

            uint appId = 0;
            bool demo = args.Length == 2 &&
                        string.Equals(args[0], "--haptics-audio-demo", StringComparison.Ordinal) &&
                        uint.TryParse(args[1], out appId) && appId != 0;
            if (args.Length != 0 && !demo)
            {
                Console.Error.WriteLine("Usage: DSX_Mod_Pipe_Example [--self-check | --haptics-audio-demo <Steam app id>]");
                return 64;
            }

            using (var client = new DsxModClient())
            {
                await client.ConnectAsync().ConfigureAwait(false);
                if (!demo)
                {
                    ServerResponse status = await client.GetDsxStatusAsync().ConfigureAwait(false);
                    Console.WriteLine(JsonConvert.SerializeObject(status, Formatting.Indented));
                    return 0;
                }
                return await HapticsAudioDemoAsync(client, appId).ConfigureAwait(false);
            }
        }

        // Plays a haptic preset, routes the game's audio to the haptics for three seconds, then plays a short beep on
        // the controller speaker, all on the controller selected in DSX (-1). A step whose switch is off in DSX
        // (Settings > Networking > Mod system) reports DisabledByUser.
        private static async Task<int> HapticsAudioDemoAsync(DsxModClient client, uint appId)
        {
            const int selected = -1;
            client.ModId = "dsx-sdk-sample";
            client.AppId = appId;

            ServerResponse status = await client.GetDsxStatusAsync().ConfigureAwait(false);
            foreach (Device device in status.Devices)
            {
                Console.WriteLine(
                    $"Controller {device.Index}: {device.DeviceType} over {device.ConnectionType}, " +
                    $"haptics {device.IsSupportHaptics}, speaker {device.IsSupportSpeaker}");
            }

            bool applied = Report("haptic preset", await client.PlayHapticPresetAsync(
                selected, HapticsWaveform.Sine, frequencyHz: 160, intensity: 26, durationMilliseconds: 300).ConfigureAwait(false));
            await Task.Delay(500).ConfigureAwait(false);

            applied &= Report("route game audio", await client.RouteGameAudioToHapticsAsync(
                selected, gainPercent: 10, band: HapticsBand.Low).ConfigureAwait(false));
            await Task.Delay(3000).ConfigureAwait(false);
            applied &= Report("stop haptics", await client.StopHapticsAsync(selected).ConfigureAwait(false));

            applied &= Report("speaker sound", await client.PlaySoundAsync(
                selected, 16000, volume: 10, samples: Beep(16000, 880, 300)).ConfigureAwait(false));
            await Task.Delay(500).ConfigureAwait(false);
            return applied ? 0 : 1;
        }

        private static bool Report(string step, ServerResponse response)
        {
            if (response.Diagnostics.Count == 0)
            {
                Console.WriteLine($"{step}: applied");
                return true;
            }
            foreach (Diagnostic diagnostic in response.Diagnostics)
                Console.WriteLine($"{step}: {diagnostic.Code} {diagnostic.Message}");
            return false;
        }

        // A sine tone at half scale with 10 ms fades, so it starts and ends without a click.
        private static short[] Beep(int sampleRate, int frequencyHz, int milliseconds)
        {
            var samples = new short[sampleRate * milliseconds / 1000];
            int fade = sampleRate / 100;
            for (int index = 0; index < samples.Length; index++)
            {
                double envelope = Math.Min(1.0, Math.Min(index, samples.Length - 1 - index) / (double)fade);
                samples[index] = (short)(Math.Sin(2 * Math.PI * frequencyHz * index / sampleRate) * envelope * short.MaxValue / 2);
            }
            return samples;
        }
    }
}
