// Пинг серверов: обычный системный ping, как в командной строке.
// На собственный запрос пинга SA-MP серверы Arizona почти никогда не отвечают, поэтому он не используется.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace OpenLauncher
{
    public static class ServerPing
    {
        private const int Attempts = 3, TimeoutMs = 1500, PauseMs = 250;

        /// <summary>Один запрос: миллисекунды или null, если ответа нет. Проверки подставляют сюда свой ответ.</summary>
        public static Func<string, Task<long?>> Probe = IcmpAsync;

        /// <summary>Среднее по величине из трёх запросов, чтобы один случайный скачок не испортил результат. null, если сервер молчит.</summary>
        public static async Task<long?> MeasureAsync(string host)
        {
            var answers = new List<long>();
            for (var i = 0; i < Attempts; i++)
            {
                if (i > 0) await Task.Delay(PauseMs);
                var ms = await Probe(host);
                if (ms != null) answers.Add(ms.Value);
                else if (answers.Count == 0 && i > 0) break; // дважды подряд нет ответа, дальше не ждём
            }
            return answers.Count == 0 ? (long?)null : answers.OrderBy(x => x).ElementAt((answers.Count - 1) / 2);
        }

        /// <summary>Измеряет все серверы одновременно. Каждый результат появляется в списке сразу.</summary>
        public static Task MeasureAllAsync(IEnumerable<Server> servers)
        {
            return Task.WhenAll(servers.Select(async s => s.SetPing(await MeasureAsync(s.Host))).ToList());
        }

        private static async Task<long?> IcmpAsync(string host)
        {
            try
            {
                using (var ping = new Ping())
                {
                    var answer = await ping.SendPingAsync(host, TimeoutMs);
                    return answer.Status == IPStatus.Success ? answer.RoundtripTime : (long?)null;
                }
            }
            // Нет интернета, адрес не найден или ping запрещён: для списка это одно и то же, пинга нет.
            catch (PingException) { return null; }
            catch (System.Net.Sockets.SocketException) { return null; }
        }
    }
}
