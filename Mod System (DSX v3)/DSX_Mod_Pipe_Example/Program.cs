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

            using (var client = new DsxModClient())
            {
                await client.ConnectAsync().ConfigureAwait(false);
                ServerResponse status = await client.GetDsxStatusAsync().ConfigureAwait(false);
                Console.WriteLine(JsonConvert.SerializeObject(status, Formatting.Indented));
            }
            return 0;
        }
    }
}
