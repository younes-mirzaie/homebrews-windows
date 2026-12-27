// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RawPhotos.Core
{
    /// <summary>Which raws a computer proved to have, and when each may be deleted from the phone.
    /// Off until someone turns it on. The app stores State and does the deleting.</summary>
    public sealed class Clearing
    {
        const string Minute = "yyyy-MM-dd HH:mm";
        readonly object _lock = new object();
        readonly Dictionary<string, DateTime> _copied = new Dictionary<string, DateTime>();   // UTC
        // The latest time seen. An empty battery can set the clock back by years; a wait that started then
        // would be over as soon as the clock is right again.
        DateTime _latest = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>How long a copied raw stays on the phone; 0 when clearing is off.</summary>
        public int Days { get; private set; }
        /// <summary>Raised, on any thread, when State must be stored.</summary>
        public event Action Changed;

        public Clearing(string state)
        {
            var lines = (state ?? "").Split('\n');
            var top = lines[0].Split('\t');   // the days and the latest time seen
            int days;
            DateTime latest;
            if (top.Length != 2 || !int.TryParse(top[0], NumberStyles.None, CultureInfo.InvariantCulture, out days) || days == 0
                || !Time(top[1], out latest)) return;
            Days = days;
            if (latest > _latest) _latest = latest;
            foreach (var line in lines.Skip(1))
            {
                var p = line.Split('\t');
                DateTime at;
                // a line cut short is dropped: the computer then proves its copy again
                if (p.Length == 2 && Time(p[1], out at))
                    _copied[p[0]] = at;
            }
        }

        static bool Time(string text, out DateTime time)
        {
            return DateTime.TryParseExact(text, Minute, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);
        }

        public string State
        {
            get
            {
                lock (_lock)
                {
                    var s = new StringBuilder(Days.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(_latest.ToString(Minute, CultureInfo.InvariantCulture));
                    foreach (var c in _copied) s.Append('\n').Append(c.Key).Append('\t').Append(c.Value.ToString(Minute, CultureInfo.InvariantCulture));
                    return s.ToString();
                }
            }
        }

        /// <summary>Turning it off forgets the copies, so turning it on again never deletes anything at once.</summary>
        public void SetDays(int days)
        {
            lock (_lock)
            {
                Days = days;
                if (days == 0) _copied.Clear();
            }
            Changed?.Invoke();
        }

        /// <summary>A computer has an exact copy: the wait starts, or starts again. While the clock is
        /// behind, it doesn't, and the computer is asked for proof again next time.</summary>
        public void Copied(string id)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                if (Days == 0 || now < _latest.AddHours(-1)) return;
                if (now > _latest) _latest = now;
                _copied[id] = now;
            }
            Changed?.Invoke();
        }

        public bool Has(string id) { lock (_lock) return _copied.ContainsKey(id); }

        /// <summary>The raws that waited so many days.</summary>
        public List<string> Due(int days)
        {
            var now = DateTime.UtcNow;
            var until = now.AddDays(-days);
            bool later;
            lock (_lock) if (later = Days > 0 && now > _latest.AddDays(1)) _latest = now;
            if (later) Changed?.Invoke();
            lock (_lock) return days == 0 ? new List<string>() : _copied.Where(c => c.Value <= until).Select(c => c.Key).ToList();
        }

        public void Forget(IEnumerable<string> ids)
        {
            lock (_lock) foreach (var id in ids) _copied.Remove(id);
            Changed?.Invoke();
        }
    }
}
