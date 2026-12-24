using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using MetroTelegram.Crypto;
using MetroTelegram.Transport;

namespace MetroTelegram.TL
{
    public class SentCodeResult
    {
        public string PhoneCodeHash { get; set; }
        public string DeliveryTypeDescription { get; set; }
        public int CodeLength { get; set; }
        public int Timeout { get; set; }
    }

    public class AuthUserResult
    {
        public long UserId { get; set; }
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public string Username { get; set; }
        public string Phone { get; set; }
        public bool Requires2Fa { get; set; }
    }

    // QR sign-in: show Url as a QR code until Expires, then call ExportLoginTokenAsync again.
    // When the user scans it on a signed-in phone, User is set (or User.Requires2Fa).
    public class LoginTokenResult
    {
        public string Url { get; set; }
        public DateTime Expires { get; set; }
        public AuthUserResult User { get; set; }
    }

    public class AuthService
    {
        private TelegramRpcEngine _rpcEngine;
        private readonly ITcpTransport _transport;
        private readonly AuthKeyStorage _storage;

        public AuthService(TelegramRpcEngine rpcEngine, ITcpTransport transport, AuthKeyStorage storage)
        {
            _rpcEngine = rpcEngine;
            _transport = transport;
            _storage = storage;
        }

        public static string SanitizePhoneNumber(string phone)
        {
            if (string.IsNullOrEmpty(phone)) return string.Empty;
            return phone.Replace("+", "").Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Trim();
        }

        public async Task<SentCodeResult> SendCodeAsync(string phoneNumber)
        {
            string cleanPhone = SanitizePhoneNumber(phoneNumber);
            for (int hop = 0; hop < 3; hop++)
            {
                var call = Tl.New("auth.sendCode",
                    "phone_number", cleanPhone,
                    "api_id", AppConfig.ApiId,
                    "api_hash", AppConfig.ApiHash,
                    "settings", Tl.New("codeSettings"));
                try
                {
                    return MapSentCode(await _rpcEngine.CallObjAsync(call));
                }
                catch (InvalidOperationException ex)
                {
                    if (ex.Message.Contains("PHONE_MIGRATE_") || ex.Message.Contains("NETWORK_MIGRATE_"))
                    {
                        await MigrateToDcAsync(TgApi.ExtractDc(ex.Message, 4));
                        continue;
                    }
                    throw;
                }
            }
            throw new InvalidOperationException("Telegram kept moving the sign-in to another server. Try again in a minute.");
        }

        public static SentCodeResult MapSentCode(TlObject sent)
        {
            if (sent == null) throw new InvalidOperationException("Telegram didn't answer. Try again.");
            if (sent.Is("auth.sentCodePaymentRequired"))
                throw new InvalidOperationException("Telegram asks for a payment to sign in this number. Sign in with the official app first.");
            if (sent.Is("auth.sentCodeSuccess"))
                throw new InvalidOperationException("Telegram signed you in without a code. Close the app and open it again.");

            var type = sent.Obj("type");
            int length = type != null && type.Has("length") ? type.Int("length") : 5;
            string desc;
            switch (type != null ? type.Name : "")
            {
                case "auth.sentCodeTypeApp": desc = "We sent the code to Telegram on your other device."; break;
                case "auth.sentCodeTypeSms":
                case "auth.sentCodeTypeSmsWord":
                case "auth.sentCodeTypeSmsPhrase":
                case "auth.sentCodeTypeFirebaseSms": desc = "We sent the code by text message to your phone."; break;
                case "auth.sentCodeTypeCall": desc = "Telegram is calling you with the code."; break;
                case "auth.sentCodeTypeFlashCall":
                case "auth.sentCodeTypeMissedCall": desc = "Telegram will call you. Enter the last digits of the number that calls."; break;
                case "auth.sentCodeTypeEmailCode": desc = "We sent the code to your email (" + type.Str("email_pattern") + ")."; break;
                case "auth.sentCodeTypeSetUpEmailRequired":
                    throw new InvalidOperationException("Telegram wants you to add a sign-in email first. Do that in the official app, then try again.");
                case "auth.sentCodeTypeFragmentSms": desc = "We sent the code to your Fragment number."; break;
                default: desc = "We sent the code. Check Telegram on your other device or your text messages."; break;
            }
            return new SentCodeResult
            {
                PhoneCodeHash = sent.Str("phone_code_hash"),
                DeliveryTypeDescription = desc,
                CodeLength = length,
                Timeout = sent.Has("timeout") ? sent.Int("timeout") : 60
            };
        }

        public async Task<AuthUserResult> SignInAsync(string phoneNumber, string phoneCodeHash, string code)
        {
            string cleanPhone = SanitizePhoneNumber(phoneNumber);
            string cleanCode = code.Trim().Replace(" ", "").Replace("-", "");
            var call = Tl.New("auth.signIn",
                "phone_number", cleanPhone,
                "phone_code_hash", phoneCodeHash.Trim(),
                "phone_code", cleanCode);
            try
            {
                return MapAuthorization(await _rpcEngine.CallObjAsync(call), cleanPhone);
            }
            catch (InvalidOperationException ex)
            {
                if (ex.Message.Contains("SESSION_PASSWORD_NEEDED"))
                    return new AuthUserResult { Requires2Fa = true, Phone = cleanPhone };
                if (ex.Message.Contains("PHONE_CODE_INVALID"))
                    throw new InvalidOperationException("That code isn't right. Check it and try again.");
                if (ex.Message.Contains("PHONE_CODE_EXPIRED"))
                    throw new InvalidOperationException("That code has expired. Go back and ask for a new one.");
                throw;
            }
        }

        public async Task<PasswordKdfParams> GetPasswordSettingsAsync()
        {
            var pw = await _rpcEngine.CallObjAsync(Tl.New("account.getPassword"));
            var algo = pw != null ? pw.Obj("current_algo") : null;
            if (algo == null || !algo.Is("passwordKdfAlgoSHA256SHA256PBKDF2HMACSHA512iter100000SHA256ModPow"))
                throw new InvalidOperationException("This account's password type isn't supported. Sign in with the official app.");
            return new PasswordKdfParams
            {
                Salt1 = algo.Bytes("salt1"),
                Salt2 = algo.Bytes("salt2"),
                G = algo.Int("g"),
                P = algo.Bytes("p"),
                SrpB = pw.Bytes("srp_B"),
                SrpId = pw.Long("srp_id"),
                Hint = pw.Str("hint")
            };
        }

        public async Task<AuthUserResult> CheckPasswordAsync(string password, PasswordKdfParams kdf, string phone)
        {
            byte[] a, m1;
            Telegram2FaSrp.ComputeSrpProof(password, kdf, out a, out m1);
            var call = Tl.New("auth.checkPassword", "password",
                Tl.New("inputCheckPasswordSRP", "srp_id", kdf.SrpId, "A", a, "M1", m1));
            try
            {
                return MapAuthorization(await _rpcEngine.CallObjAsync(call), phone);
            }
            catch (InvalidOperationException ex)
            {
                if (ex.Message.Contains("PASSWORD_HASH_INVALID"))
                    throw new InvalidOperationException("That password isn't right. Try again.");
                throw;
            }
        }

        public async Task<LoginTokenResult> ExportLoginTokenAsync()
        {
            try
            {
                var token = await _rpcEngine.CallObjAsync(Tl.New("auth.exportLoginToken",
                    "api_id", AppConfig.ApiId, "api_hash", AppConfig.ApiHash, "except_ids", new List<object>()));
                for (int hop = 0; token != null && token.Is("auth.loginTokenMigrateTo") && hop < 2; hop++)
                {
                    await MigrateToDcAsync(token.Int("dc_id"));
                    token = await _rpcEngine.CallObjAsync(Tl.New("auth.importLoginToken", "token", token.Bytes("token")));
                }
                return MapLoginToken(token);
            }
            catch (InvalidOperationException ex)
            {
                if (ex.Message.Contains("SESSION_PASSWORD_NEEDED"))
                    return new LoginTokenResult { User = new AuthUserResult { Requires2Fa = true } };
                throw;
            }
        }

        public static LoginTokenResult MapLoginToken(TlObject token)
        {
            if (token == null) throw new InvalidOperationException("Telegram didn't answer. Try again.");
            if (token.Is("auth.loginTokenSuccess"))
                return new LoginTokenResult { User = MapAuthorization(token.Obj("authorization"), "") };
            if (!token.Is("auth.loginToken"))
                throw new InvalidOperationException("Telegram sent an answer RetroTel doesn't know. Try signing in with your phone number.");
            string b64 = Convert.ToBase64String(token.Bytes("token")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return new LoginTokenResult
            {
                Url = "tg://login?token=" + b64,
                Expires = TgApi.FromUnix(token.Int("expires"))
            };
        }

        public static AuthUserResult MapAuthorization(TlObject auth, string phone)
        {
            if (auth != null && auth.Is("auth.authorizationSignUpRequired"))
                throw new InvalidOperationException("This number has no Telegram account yet. Create one in the official app first.");
            var user = auth != null ? auth.Obj("user") : null;
            if (user == null || !user.Is("user"))
                throw new InvalidOperationException("Sign-in failed. Try again.");
            return new AuthUserResult
            {
                UserId = user.Long("id"),
                FirstName = user.Str("first_name"),
                LastName = user.Str("last_name"),
                Username = user.Str("username"),
                Phone = string.IsNullOrEmpty(phone) ? user.Str("phone") : phone,
                Requires2Fa = false
            };
        }

        private async Task MigrateToDcAsync(int dcId)
        {
            DataCenter targetDc = DataCenter.GetDc(dcId);
            _transport.Disconnect();
            _storage.Clear();
            _storage.CurrentDcId = dcId;
            await _transport.ConnectAsync(targetDc);
            await new AuthKeyHandshake(_transport).ExecuteAsync(_storage);
            _storage.Save(_storage.AuthKey, _storage.ServerSalt, _storage.TimeOffset, dcId);
            _rpcEngine = new TelegramRpcEngine(_transport, _storage);
            await _rpcEngine.CallAsync(Tl.New("help.getConfig"), 25000, wrapInitConnection: true);
            Debug.WriteLine("[AuthService] moved to DC" + dcId);
        }
    }
}
