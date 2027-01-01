using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TaskAlert
{
    // deck.json holds pictures with names in them, so it's encrypted with a key made fresh at every start. The key is in
    // the file too, encrypted by Windows for your account. The plugin can't ask Windows for it, so it asks TaskAlert:
    // "TaskAlert.exe /deckkey <the encrypted key>" prints it.
    static class DeckSeal
    {
        static readonly byte[] For = Encoding.UTF8.GetBytes("TaskAlert deck pictures");
        static byte[] key;          // 32 bytes to encrypt with, 32 to sign with
        static string sealedKey;

        public static string Wrap(string json, int pid, bool running)
        {
            if (key == null)
            {
                byte[] k = new byte[64];
                using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(k);
                sealedKey = Convert.ToBase64String(ProtectedData.Protect(k, For, DataProtectionScope.CurrentUser));
                key = k;
            }
            byte[] text = Encoding.UTF8.GetBytes(json), all;
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                aes.Key = Part(0); aes.GenerateIV();
                using (ICryptoTransform t = aes.CreateEncryptor())
                using (MemoryStream m = new MemoryStream())
                {
                    m.Write(aes.IV, 0, 16);
                    byte[] c = t.TransformFinalBlock(text, 0, text.Length);
                    m.Write(c, 0, c.Length);
                    byte[] mac;
                    using (HMACSHA256 h = new HMACSHA256(Part(32))) mac = h.ComputeHash(m.ToArray());
                    m.Write(mac, 0, 32);
                    all = m.ToArray();
                }
            }
            return "{\"running\":" + (running ? "true" : "false") + ",\"pid\":" + pid + ",\"key\":\"" + sealedKey + "\",\"sealed\":\"" + Convert.ToBase64String(all) + "\"}";
        }
        static byte[] Part(int from) { byte[] b = new byte[32]; Buffer.BlockCopy(key, from, b, 0, 32); return b; }

        // The key for the plugin, or "" for anything else.
        public static string Key(string sealedText)
        {
            try
            {
                if (sealedText.Length > 2000) return "";
                byte[] k = ProtectedData.Unprotect(Convert.FromBase64String(sealedText), For, DataProtectionScope.CurrentUser);
                return k.Length == 64 ? BitConverter.ToString(k).Replace("-", "").ToLowerInvariant() : "";
            }
            catch { return ""; }
        }
    }
}
