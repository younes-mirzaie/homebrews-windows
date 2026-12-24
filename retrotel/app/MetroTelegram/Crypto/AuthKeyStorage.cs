using System;
using System.IO.IsolatedStorage;
using System.Security.Cryptography;

namespace MetroTelegram.Crypto
{
    public class AuthKeyStorage
    {
        private readonly bool _isInMemoryOnly;

        // Legacy plain-text key from Amigram builds; migrated to K(KeyAuthKeySealed) on first load.
        private const string KeyAuthKey = "TG_AuthKey";
        private const string KeyAuthKeySealed = "TG_AuthKeySealed";
        private const string KeyAuthKeyId = "TG_AuthKeyId";
        private const string KeyServerSalt = "TG_ServerSalt";
        private const string KeyTimeOffset = "TG_TimeOffset";
        private const string KeyCurrentDcId = "TG_CurrentDcId";
        private const string KeySessionId = "TG_SessionId";
        private const string KeyUserId = "TG_UserId";
        private const string KeyUserPhone = "TG_UserPhone";
        private const string KeyUserName = "TG_UserName";
        private const string KeyIsAuthorized = "TG_IsAuthorized";

        public byte[] AuthKey { get; private set; }
        public long AuthKeyId { get; private set; }
        public ulong ServerSalt { get; set; }
        public int TimeOffset { get; set; }
        public int CurrentDcId { get; set; }
        public long SessionId { get; set; }

        public long CurrentUserId { get; set; }
        public string CurrentUserPhone { get; set; }
        public string CurrentUserName { get; set; }
        public bool IsAuthorized { get; set; }

        public bool HasAuthKey => AuthKey != null && AuthKey.Length == 256;

        /// <summary>Which signed-in account this is. Account 0 keeps the original setting names.</summary>
        public int Slot { get; private set; }

        string K(string name) { return Slot == 0 ? name : "A" + Slot + "_" + name; }

        public AuthKeyStorage(bool isInMemoryOnly = false) : this(ActiveSlot, isInMemoryOnly) { }

        public AuthKeyStorage(int slot, bool isInMemoryOnly = false)
        {
            Slot = slot;
            _isInMemoryOnly = isInMemoryOnly;
        }

        // ---------------- several accounts on one device ----------------

        private const string KeyActiveSlot = "TG_ActiveSlot";

        /// <summary>The account the app uses now.</summary>
        public static int ActiveSlot
        {
            get { var st = IsolatedStorageSettings.ApplicationSettings; return st.Contains(KeyActiveSlot) ? (int)st[KeyActiveSlot] : 0; }
            set { var st = IsolatedStorageSettings.ApplicationSettings; st[KeyActiveSlot] = value; st.Save(); }
        }

        /// <summary>Every account signed in on this device (looks at the first ten slots).</summary>
        public static System.Collections.Generic.List<AuthKeyStorage> SignedInAccounts()
        {
            var list = new System.Collections.Generic.List<AuthKeyStorage>();
            for (int i = 0; i < 10; i++)
            {
                var a = new AuthKeyStorage(i);
                if (a.ReadsAsSignedIn()) { a.Load(); list.Add(a); }
            }
            return list;
        }

        /// <summary>The first slot with no account in it.</summary>
        public static int FreeSlot()
        {
            for (int i = 0; i < 10; i++) if (!new AuthKeyStorage(i).ReadsAsSignedIn()) return i;
            return -1;
        }

        bool ReadsAsSignedIn()
        {
            var st = IsolatedStorageSettings.ApplicationSettings;
            return st.Contains(K(KeyIsAuthorized)) && (bool)st[K(KeyIsAuthorized)] && st.Contains(K(KeyAuthKeySealed));
        }

        public void Load()
        {
            if (_isInMemoryOnly) return;

            var settings = IsolatedStorageSettings.ApplicationSettings;

            CurrentDcId = settings.Contains(K(KeyCurrentDcId)) ? (int)settings[K(KeyCurrentDcId)] : 2;

            if (settings.Contains(K(KeyAuthKey)))
            {
                // Migrate an unencrypted key: seal it and drop the plain copy.
                settings[K(KeyAuthKeySealed)] = SecureStore.Seal((byte[])settings[K(KeyAuthKey)]);
                settings.Remove(K(KeyAuthKey));
                settings.Save();
            }

            if (settings.Contains(K(KeyAuthKeySealed)))
            {
                AuthKey = SecureStore.Unseal((byte[])settings[K(KeyAuthKeySealed)]);
                if (AuthKey != null && AuthKey.Length == 256)
                {
                    AuthKeyId = (long)settings[K(KeyAuthKeyId)];
                    ServerSalt = (ulong)settings[K(KeyServerSalt)];
                    TimeOffset = settings.Contains(K(KeyTimeOffset)) ? (int)settings[K(KeyTimeOffset)] : 0;
                }
                else
                {
                    // Unreadable key (e.g. restored backup): start over with a fresh sign-in.
                    AuthKey = null;
                    settings.Remove(K(KeyAuthKeySealed));
                    settings.Remove(K(KeyIsAuthorized));
                    settings.Save();
                }
            }

            if (settings.Contains(K(KeySessionId)))
            {
                SessionId = (long)settings[K(KeySessionId)];
            }
            else
            {
                GenerateNewSessionId();
            }

            if (settings.Contains(K(KeyIsAuthorized)))
            {
                IsAuthorized = (bool)settings[K(KeyIsAuthorized)];
                CurrentUserId = settings.Contains(K(KeyUserId)) ? (long)settings[K(KeyUserId)] : 0;
                CurrentUserPhone = settings.Contains(K(KeyUserPhone)) ? (string)settings[K(KeyUserPhone)] : string.Empty;
                CurrentUserName = settings.Contains(K(KeyUserName)) ? (string)settings[K(KeyUserName)] : string.Empty;
            }
        }

        public void GenerateNewSessionId()
        {
            byte[] bytes = new byte[8];
            var rng = Rng.Create();
            rng.GetBytes(bytes);

            SessionId = BitConverter.ToInt64(bytes, 0);

            if (!_isInMemoryOnly)
            {
                var settings = IsolatedStorageSettings.ApplicationSettings;
                settings[K(KeySessionId)] = SessionId;
                settings.Save();
            }
        }

        public void ClearPending2FaState()
        {
        }

        public void Save(byte[] authKey, ulong serverSalt, int timeOffset, int dcId = 0)
        {
            AuthKey = authKey;
            ServerSalt = serverSalt;
            TimeOffset = timeOffset;
            if (dcId > 0) CurrentDcId = dcId;

            if (authKey != null && authKey.Length == 256)
            {
                using (HashAlgorithm sha1 = MetroTelegram.Crypto.Hashes.Sha1())
                {
                    byte[] sha = sha1.ComputeHash(authKey);
                    AuthKeyId = BitConverter.ToInt64(sha, 12);
                }
            }
            else
            {
                AuthKeyId = 0;
            }

            if (!_isInMemoryOnly)
            {
                var settings = IsolatedStorageSettings.ApplicationSettings;
                settings[K(KeyAuthKeySealed)] = SecureStore.Seal(AuthKey);
                settings.Remove(K(KeyAuthKey));
                settings[K(KeyAuthKeyId)] = AuthKeyId;
                settings[K(KeyServerSalt)] = ServerSalt;
                settings[K(KeyTimeOffset)] = TimeOffset;
                settings[K(KeyCurrentDcId)] = CurrentDcId;
                settings.Save();
            }
        }

        public void SaveUserProfile(long userId, string phone, string name)
        {
            CurrentUserId = userId;
            CurrentUserPhone = phone;
            CurrentUserName = name;
            IsAuthorized = true;

            if (!_isInMemoryOnly)
            {
                var settings = IsolatedStorageSettings.ApplicationSettings;
                settings[K(KeyUserId)] = CurrentUserId;
                settings[K(KeyUserPhone)] = CurrentUserPhone;
                settings[K(KeyUserName)] = CurrentUserName;
                settings[K(KeyIsAuthorized)] = true;
                settings.Save();
            }
        }

        public void Clear()
        {
            AuthKey = null;
            AuthKeyId = 0;
            ServerSalt = 0;
            TimeOffset = 0;
            IsAuthorized = false;
            CurrentUserId = 0;
            CurrentUserPhone = null;
            CurrentUserName = null;
            GenerateNewSessionId();

            if (!_isInMemoryOnly)
            {
                var settings = IsolatedStorageSettings.ApplicationSettings;
                settings.Remove(K(KeyAuthKey));
                settings.Remove(K(KeyAuthKeySealed));
                settings.Remove(K(KeyAuthKeyId));
                settings.Remove(K(KeyServerSalt));
                settings.Remove(K(KeyTimeOffset));
                settings.Remove(K(KeyUserId));
                settings.Remove(K(KeyUserPhone));
                settings.Remove(K(KeyUserName));
                settings.Remove(K(KeyIsAuthorized));
                settings.Save();
            }
        }
    }
}