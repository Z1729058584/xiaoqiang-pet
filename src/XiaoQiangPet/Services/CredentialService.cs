using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace XiaoQiangPet.Services;

public sealed class CredentialService
{
    private const string DeepSeekTarget = "XiaoQiangPet/DeepSeekApiKey";
    private const string AliyunAccessKeyIdTarget = "XiaoQiangPet/AliyunAccessKeyId";
    private const string AliyunAccessKeySecretTarget = "XiaoQiangPet/AliyunAccessKeySecret";
    private const string ImageApiKeyTarget = "XiaoQiangPet/ImageApiKey";
    private const uint CredentialTypeGeneric = 1;
    private const uint CredentialPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public string? ReadApiKey() => ReadSecret(DeepSeekTarget);

    public void SaveApiKey(string apiKey) => SaveSecret(DeepSeekTarget, apiKey, "DeepSeek API");

    public void DeleteApiKey() => DeleteSecret(DeepSeekTarget);

    public string? ReadAliyunAccessKeyId() => ReadSecret(AliyunAccessKeyIdTarget);

    public void SaveAliyunAccessKeyId(string value) => SaveSecret(AliyunAccessKeyIdTarget, value, "Aliyun AccessKeyId");

    public string? ReadAliyunAccessKeySecret() => ReadSecret(AliyunAccessKeySecretTarget);

    public void SaveAliyunAccessKeySecret(string value) => SaveSecret(AliyunAccessKeySecretTarget, value, "Aliyun AccessKeySecret");

    public string? ReadImageApiKey() => ReadSecret(ImageApiKeyTarget);
    public void SaveImageApiKey(string value) => SaveSecret(ImageApiKeyTarget, value, "Image API");
    public void DeleteImageApiKey() => DeleteSecret(ImageApiKeyTarget);

    private static string? ReadSecret(string targetName)
    {
        if (!CredRead(targetName, CredentialTypeGeneric, 0, out var pointer))
        {
            return Marshal.GetLastWin32Error() == ErrorNotFound
                ? null
                : throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            return credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0
                ? null
                : Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    private static void SaveSecret(string targetName, string value, string userName)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            DeleteSecret(targetName);
            return;
        }

        var blob = Marshal.StringToCoTaskMemUni(trimmed);
        try
        {
            var credential = new NativeCredential
            {
                Type = CredentialTypeGeneric,
                TargetName = targetName,
                CredentialBlobSize = (uint)(trimmed.Length * sizeof(char)),
                CredentialBlob = blob,
                Persist = CredentialPersistLocalMachine,
                UserName = userName
            };
            if (!CredWrite(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(blob);
        }
    }

    private static void DeleteSecret(string targetName)
    {
        if (CredDelete(targetName, CredentialTypeGeneric, 0)) return;
        var error = Marshal.GetLastWin32Error();
        if (error != ErrorNotFound) throw new Win32Exception(error);
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }
}
