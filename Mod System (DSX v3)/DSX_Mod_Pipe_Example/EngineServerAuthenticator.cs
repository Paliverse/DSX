using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DSX.ModSdk
{
    internal sealed class AuthenticatedEngine : IDisposable
    {
        private readonly SafeProcessHandle _process;
        private readonly IReadOnlyList<SafeFileHandle> _retainedFiles;
        private readonly uint _processId;
        private readonly long _creationTimeUtcTicks;
        private readonly CancellationTokenSource _processExit = new CancellationTokenSource();
        private readonly WaitHandle _processWaitHandle;
        private readonly RegisteredWaitHandle _exitRegistration;
        private int _disposed;

        internal AuthenticatedEngine(
            SafeProcessHandle process,
            IReadOnlyList<SafeFileHandle> retainedFiles,
            uint processId,
            long creationTimeUtcTicks)
        {
            _process = process;
            _retainedFiles = retainedFiles;
            _processId = processId;
            _creationTimeUtcTicks = creationTimeUtcTicks;
            _processWaitHandle = new ProcessWaitHandle(process);
            try
            {
                _exitRegistration = ThreadPool.RegisterWaitForSingleObject(
                    _processWaitHandle,
                    (state, _) => ((AuthenticatedEngine)state).TryCancelProcessExit(),
                    this,
                    Timeout.Infinite,
                    true);
            }
            catch
            {
                _processWaitHandle.Dispose();
                _processExit.Dispose();
                throw;
            }
        }

        internal CancellationToken ProcessExitCancellationToken => _processExit.Token;

        internal void DemandStillConnected(SafePipeHandle pipe)
        {
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(AuthenticatedEngine));
            EngineServerAuthenticator.DemandSameLiveProcess(
                pipe,
                _process,
                _processId,
                _creationTimeUtcTicks);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _exitRegistration.Unregister(null);
            TryCancelProcessExit();
            _processWaitHandle.Dispose();
            foreach (SafeFileHandle file in _retainedFiles)
                file.Dispose();
            _process.Dispose();
            _processExit.Dispose();
        }

        private void TryCancelProcessExit()
        {
            try
            {
                _processExit.Cancel();
            }
            catch (AggregateException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private sealed class ProcessWaitHandle : WaitHandle
        {
            internal ProcessWaitHandle(SafeProcessHandle process)
            {
                SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), false);
            }
        }
    }

    internal static class EngineServerAuthenticator
    {
        private const uint ProcessQueryLimitedInformation = 0x00001000;
        private const uint Synchronize = 0x00100000;
        private const uint GenericReadExecute = 0xA0000000;
        private const uint FileShareRead = 0x00000001;
        private const uint OpenExisting = 3;
        private const uint FileAttributeNormal = 0x00000080;
        private const int ProcessImageFileMapping = 44;
        private const uint WaitTimeout = 0x00000102;
        private const uint WinTrustRevocationCheckNone = 0x00000010;
        private const uint WinTrustCacheOnlyUrlRetrieval = 0x00001000;
        private const string ExpectedPublisherThumbprint = "0691743431BBA4BA653CFC51DB5AD257134B7FE3";
        private const string ExpectedProductName = "DSX";
        private static readonly Guid WinTrustActionGenericVerifyV2 =
            new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

        internal static AuthenticatedEngine Authenticate(SafePipeHandle pipe)
        {
            if (pipe == null)
                throw new ArgumentNullException(nameof(pipe));
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                throw Denied("DSX Engine authentication requires Windows.");

            SafeProcessHandle process = null;
            var retainedFiles = new List<SafeFileHandle>();
            try
            {
                uint processId = GetServerProcessId(pipe);
                process = OpenProcess(
                    ProcessQueryLimitedInformation | Synchronize,
                    false,
                    processId);
                if (process == null || process.IsInvalid)
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                long creationTime = GetCreationTimeUtcTicks(process);
                string reportedImagePath = QueryProcessImagePath(process);
                SafeFileHandle image = OpenRetainedFile(reportedImagePath);
                retainedFiles.Add(image);
                string canonicalImagePath = ResolveFinalPath(image);
                if (!PathsEqual(reportedImagePath, canonicalImagePath))
                    throw Denied("The Engine process image path was not canonical.");

                DemandMappedProcessImage(process, image);
                EngineManifest manifest = ResolveManifest(canonicalImagePath);
                ValidateExecutableIdentity(canonicalImagePath, manifest);
                ValidateSignedFile(canonicalImagePath, image);

                foreach (string module in manifest.Modules)
                {
                    string expectedPath = Path.Combine(manifest.BinaryDirectory, module);
                    SafeFileHandle retained = OpenRetainedFile(expectedPath);
                    retainedFiles.Add(retained);
                    string canonicalPath = ResolveFinalPath(retained);
                    if (!PathsEqual(expectedPath, canonicalPath))
                        throw Denied("An Engine module path was not canonical: " + module);
                    ValidateSignedFile(canonicalPath, retained);
                }

                string primaryAssemblyPath = Path.Combine(
                    manifest.BinaryDirectory,
                    manifest.PrimaryAssemblyFileName);
                string assemblyName = AssemblyName.GetAssemblyName(primaryAssemblyPath).Name;
                if (!string.Equals(assemblyName, manifest.PrimaryAssemblyName, StringComparison.Ordinal))
                    throw Denied("The Engine primary managed assembly identity was not valid.");

                DemandSameLiveProcess(pipe, process, processId, creationTime);
                var authenticated = new AuthenticatedEngine(
                    process,
                    retainedFiles,
                    processId,
                    creationTime);
                process = null;
                retainedFiles = new List<SafeFileHandle>();
                return authenticated;
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw Denied("The named-pipe server was not an authentic DSX Engine.", exception);
            }
            finally
            {
                foreach (SafeFileHandle file in retainedFiles)
                    file.Dispose();
                if (process != null)
                    process.Dispose();
            }
        }

        internal static void DemandSameLiveProcess(
            SafePipeHandle pipe,
            SafeProcessHandle process,
            uint expectedProcessId,
            long expectedCreationTimeUtcTicks)
        {
            try
            {
                if (GetServerProcessId(pipe) != expectedProcessId ||
                    GetCreationTimeUtcTicks(process) != expectedCreationTimeUtcTicks ||
                    WaitForSingleObject(process, 0) != WaitTimeout)
                {
                    throw Denied("The authenticated DSX Engine process changed or exited.");
                }
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw Denied("The authenticated DSX Engine process could not be revalidated.", exception);
            }
        }

        internal static EngineManifest ResolveManifest(string imagePath)
        {
            string directory = Path.GetDirectoryName(imagePath);
            if (directory == null)
                throw Denied("The server was outside the canonical DSX Engine/Tray directory.");

            string versionedRoot = ResolveVersionedEngineTrayRoot();
            bool reservedVersionedCache = versionedRoot != null &&
                                          IsSameOrDescendantPath(directory, versionedRoot);
            bool versionedLayout = versionedRoot != null &&
                                   IsVersionedEngineTrayDirectory(directory, versionedRoot);
            bool packagedLayout = !reservedVersionedCache &&
                                  IsPackagedEngineTrayDirectory(directory);
            if (!packagedLayout && !versionedLayout)
                throw Denied("The server was outside the canonical DSX Engine/Tray directory.");

            string fileName = Path.GetFileName(imagePath);
            if (versionedLayout &&
                !string.Equals(fileName, "DSX.Engine.Tray.Windows.exe", StringComparison.OrdinalIgnoreCase))
            {
                throw Denied("The server executable was not an admitted DSX Engine role.");
            }

            if (string.Equals(fileName, "DSX.Engine.Host.exe", StringComparison.OrdinalIgnoreCase))
            {
                return new EngineManifest(
                    directory,
                    "DSX.Engine.Host.dll",
                    "DSX.Engine.Host",
                    new[]
                    {
                        "DSX.Engine.Host.dll",
                        "DSX.Engine.Core.dll",
                        "DSX.Engine.Windows.dll",
                        "WindowsInputCore.dll"
                    });
            }
            if (string.Equals(fileName, "DSX.Engine.Tray.Windows.exe", StringComparison.OrdinalIgnoreCase))
            {
                return new EngineManifest(
                    directory,
                    "DSX.Engine.Tray.Windows.dll",
                    "DSX.Engine.Tray.Windows",
                    new[]
                    {
                        "DSX.Engine.Tray.Windows.dll",
                        "DSX.Engine.Host.dll",
                        "DSX.Engine.Core.dll",
                        "DSX.Engine.Windows.dll",
                        "WindowsInputCore.dll"
                    });
            }
            throw Denied("The server executable was not an admitted DSX Engine role.");
        }

        private static bool IsPackagedEngineTrayDirectory(string directory)
        {
            string engineDirectory = Path.GetDirectoryName(directory);
            return string.Equals(Path.GetFileName(directory), "Tray", StringComparison.OrdinalIgnoreCase) &&
                   engineDirectory != null &&
                   string.Equals(Path.GetFileName(engineDirectory), "Engine", StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveVersionedEngineTrayRoot()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(localAppData)
                ? null
                : Path.Combine(localAppData, "DSX", "Engine", "Tray");
        }

        private static bool IsVersionedEngineTrayDirectory(string directory, string versionedRoot)
        {
            string deploymentIdentity = Path.GetFileName(directory);
            string deploymentRoot = Path.GetDirectoryName(directory);
            return IsValidDeploymentIdentity(deploymentIdentity) &&
                   deploymentRoot != null &&
                   PathsEqual(deploymentRoot, versionedRoot);
        }

        private static bool IsSameOrDescendantPath(string path, string root)
        {
            string normalizedPath = NormalizePath(path);
            string normalizedRoot = NormalizePath(root);
            if (string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                return true;
            if (normalizedPath.Length <= normalizedRoot.Length ||
                !normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            char separator = normalizedPath[normalizedRoot.Length];
            return separator == Path.DirectorySeparatorChar ||
                   separator == Path.AltDirectorySeparatorChar;
        }

        private static bool IsValidDeploymentIdentity(string identity)
        {
            if (string.IsNullOrEmpty(identity) ||
                identity.Length > 96 ||
                !IsAsciiLetterOrDigit(identity[0]) ||
                !IsAsciiLetterOrDigit(identity[identity.Length - 1]))
            {
                return false;
            }

            foreach (char character in identity)
            {
                if (!IsAsciiLetterOrDigit(character) &&
                    character != '.' &&
                    character != '-' &&
                    character != '_')
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsAsciiLetterOrDigit(char character) =>
            character >= 'A' && character <= 'Z' ||
            character >= 'a' && character <= 'z' ||
            character >= '0' && character <= '9';

        private static void ValidateExecutableIdentity(string imagePath, EngineManifest manifest)
        {
            FileVersionInfo version = FileVersionInfo.GetVersionInfo(imagePath);
            if (!string.Equals(
                    version.OriginalFilename,
                    manifest.PrimaryAssemblyFileName,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(version.ProductName, ExpectedProductName, StringComparison.Ordinal))
            {
                throw Denied("The server executable product identity was not valid.");
            }
        }

        private static void ValidateSignedFile(string path, SafeFileHandle file)
        {
            string thumbprint = ResolveVerifiedSignerThumbprint(path, file);
            if (!string.Equals(
                    NormalizeThumbprint(thumbprint),
                    ExpectedPublisherThumbprint,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw Denied("An Engine file was not signed by the expected DSX publisher: " + Path.GetFileName(path));
            }
        }

        private static string ResolveVerifiedSignerThumbprint(string path, SafeFileHandle retainedFile)
        {
            IntPtr pathPointer = IntPtr.Zero;
            IntPtr fileInfoPointer = IntPtr.Zero;
            Guid action = WinTrustActionGenericVerifyV2;
            WinTrustData trustData = default(WinTrustData);
            bool stateOpened = false;
            try
            {
                pathPointer = Marshal.StringToCoTaskMemUni(path);
                var fileInfo = new WinTrustFileInfo
                {
                    Size = (uint)Marshal.SizeOf(typeof(WinTrustFileInfo)),
                    FilePath = pathPointer,
                    FileHandle = retainedFile.DangerousGetHandle(),
                    KnownSubject = IntPtr.Zero
                };
                fileInfoPointer = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WinTrustFileInfo)));
                Marshal.StructureToPtr(fileInfo, fileInfoPointer, false);
                trustData = new WinTrustData
                {
                    Size = (uint)Marshal.SizeOf(typeof(WinTrustData)),
                    UIChoice = 2,
                    RevocationChecks = 0,
                    UnionChoice = 1,
                    UnionData = fileInfoPointer,
                    StateAction = 1,
                    ProviderFlags = WinTrustRevocationCheckNone | WinTrustCacheOnlyUrlRetrieval
                };

                int result = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);
                stateOpened = true;
                if (result != 0)
                    return null;

                IntPtr providerData = WTHelperProvDataFromStateData(trustData.StateHandle);
                IntPtr signer = providerData == IntPtr.Zero
                    ? IntPtr.Zero
                    : WTHelperGetProvSignerFromChain(providerData, 0, false, 0);
                if (signer == IntPtr.Zero || Marshal.ReadInt32(signer, 12) == 0)
                    return null;

                IntPtr certificateChain = Marshal.ReadIntPtr(signer, 16);
                if (certificateChain == IntPtr.Zero)
                    return null;
                IntPtr certificateContext = Marshal.ReadIntPtr(certificateChain, IntPtr.Size);
                if (certificateContext == IntPtr.Zero)
                    return null;
                IntPtr encodedData = Marshal.ReadIntPtr(certificateContext, IntPtr.Size);
                int encodedSize = Marshal.ReadInt32(certificateContext, IntPtr.Size * 2);
                if (encodedData == IntPtr.Zero || encodedSize <= 0)
                    return null;

                var rawCertificate = new byte[encodedSize];
                Marshal.Copy(encodedData, rawCertificate, 0, encodedSize);
                using (var certificate = new X509Certificate2(rawCertificate))
                    return certificate.Thumbprint;
            }
            finally
            {
                if (stateOpened)
                {
                    trustData.StateAction = 2;
                    WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);
                }
                if (fileInfoPointer != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(fileInfoPointer);
                if (pathPointer != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(pathPointer);
            }
        }

        private static string NormalizeThumbprint(string value) =>
            string.IsNullOrWhiteSpace(value)
                ? string.Empty
                : value.Replace(" ", string.Empty).ToUpperInvariant();

        private static SafeFileHandle OpenRetainedFile(string path)
        {
            SafeFileHandle file = CreateFileW(
                NormalizePath(path),
                GenericReadExecute,
                FileShareRead,
                IntPtr.Zero,
                OpenExisting,
                FileAttributeNormal,
                IntPtr.Zero);
            if (file.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                file.Dispose();
                throw new Win32Exception(error);
            }
            return file;
        }

        private static void DemandMappedProcessImage(
            SafeProcessHandle process,
            SafeFileHandle candidateImage)
        {
            IntPtr candidateHandle = candidateImage.DangerousGetHandle();
            int status = NtQueryInformationProcess(
                process,
                ProcessImageFileMapping,
                ref candidateHandle,
                IntPtr.Size,
                out _);
            if (status != 0)
                throw Denied("The retained executable was not the image mapped by the pipe server.");
        }

        private static uint GetServerProcessId(SafePipeHandle pipe)
        {
            uint processId;
            if (!GetNamedPipeServerProcessId(pipe, out processId) || processId == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return processId;
        }

        private static long GetCreationTimeUtcTicks(SafeProcessHandle process)
        {
            FileTime creation;
            FileTime exit;
            FileTime kernel;
            FileTime user;
            if (!GetProcessTimes(process, out creation, out exit, out kernel, out user))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            long fileTime = unchecked((long)(((ulong)creation.High << 32) | creation.Low));
            return DateTime.FromFileTimeUtc(fileTime).Ticks;
        }

        private static string QueryProcessImagePath(SafeProcessHandle process)
        {
            var path = new StringBuilder(512);
            while (true)
            {
                int length = path.Capacity;
                if (QueryFullProcessImageNameW(process, 0, path, ref length))
                    return NormalizePath(path.ToString(0, length));
                int error = Marshal.GetLastWin32Error();
                if (error != 122 || path.Capacity >= 32768)
                    throw new Win32Exception(error);
                path.Capacity *= 2;
            }
        }

        private static string ResolveFinalPath(SafeFileHandle file)
        {
            var path = new StringBuilder(512);
            uint length = GetFinalPathNameByHandleW(file, path, (uint)path.Capacity, 0);
            if (length >= path.Capacity)
            {
                path.Capacity = checked((int)length + 1);
                length = GetFinalPathNameByHandleW(file, path, (uint)path.Capacity, 0);
            }
            if (length == 0 || length >= path.Capacity)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return NormalizePath(path.ToString(0, (int)length));
        }

        private static bool PathsEqual(string left, string right) =>
            string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);

        private static string NormalizePath(string path)
        {
            string normalized = Path.GetFullPath(path);
            if (normalized.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase))
                normalized = "\\\\" + normalized.Substring(8);
            else if (normalized.StartsWith("\\\\?\\", StringComparison.Ordinal))
                normalized = normalized.Substring(4);
            return normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static UnauthorizedAccessException Denied(string message, Exception inner = null) =>
            new UnauthorizedAccessException(message, inner);

        internal sealed class EngineManifest
        {
            internal EngineManifest(
                string binaryDirectory,
                string primaryAssemblyFileName,
                string primaryAssemblyName,
                IReadOnlyList<string> modules)
            {
                BinaryDirectory = binaryDirectory;
                PrimaryAssemblyFileName = primaryAssemblyFileName;
                PrimaryAssemblyName = primaryAssemblyName;
                Modules = modules;
            }

            internal string BinaryDirectory { get; }
            internal string PrimaryAssemblyFileName { get; }
            internal string PrimaryAssemblyName { get; }
            internal IReadOnlyList<string> Modules { get; }
        }


        [StructLayout(LayoutKind.Sequential)]
        private struct FileTime
        {
            public uint Low;
            public uint High;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinTrustFileInfo
        {
            public uint Size;
            public IntPtr FilePath;
            public IntPtr FileHandle;
            public IntPtr KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinTrustData
        {
            public uint Size;
            public IntPtr PolicyCallbackData;
            public IntPtr SipClientData;
            public uint UIChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr UnionData;
            public uint StateAction;
            public IntPtr StateHandle;
            public IntPtr UrlReference;
            public uint ProviderFlags;
            public uint UiContext;
            public IntPtr SignatureSettings;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeProcessHandle OpenProcess(
            uint desiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
            uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageNameW(
            SafeProcessHandle process,
            uint flags,
            StringBuilder executableName,
            ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetProcessTimes(
            SafeProcessHandle process,
            out FileTime creationTime,
            out FileTime exitTime,
            out FileTime kernelTime,
            out FileTime userTime);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            SafeFileHandle file,
            StringBuilder filePath,
            uint filePathLength,
            uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetNamedPipeServerProcessId(
            SafePipeHandle pipe,
            out uint serverProcessId);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(
            SafeProcessHandle process,
            int processInformationClass,
            ref IntPtr processInformation,
            int processInformationLength,
            out int returnLength);

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, EntryPoint = "WinVerifyTrust")]
        private static extern int WinVerifyTrust(
            IntPtr window,
            ref Guid actionId,
            ref WinTrustData data);

        [DllImport("wintrust.dll", EntryPoint = "WTHelperProvDataFromStateData")]
        private static extern IntPtr WTHelperProvDataFromStateData(IntPtr stateData);

        [DllImport("wintrust.dll", EntryPoint = "WTHelperGetProvSignerFromChain")]
        private static extern IntPtr WTHelperGetProvSignerFromChain(
            IntPtr providerData,
            uint signerIndex,
            [MarshalAs(UnmanagedType.Bool)] bool counterSigner,
            uint counterSignerIndex);
    }
}
