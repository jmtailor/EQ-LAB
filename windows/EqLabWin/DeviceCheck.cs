using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace EqLabWin
{
    enum ApoState { Unknown, NoDevice, Usable, NotInstalled, EnhancementsOff }

    sealed class DeviceStatus
    {
        public readonly string Id;
        public readonly string Name;
        public readonly ApoState State;

        public DeviceStatus(string id, string name, ApoState state)
        {
            Id = id;
            Name = name;
            State = state;
        }

        public string Key { get { return Id + "|" + Name + "|" + State; } }
    }

    /// <summary>
    /// 현재 기본 출력 장치에 Equalizer APO 가 걸려 있는지 1.5초마다 확인한다(읽기만 한다).
    /// 스펙트럼 캡처와 따로 돌아서 스펙트럼을 꺼도 동작한다.
    /// 판정은 Equalizer APO 의 Device Selector 와 같이 장치의 FxProperties 에 APO 의 GUID 가 등록됐는지로 한다.
    /// (EqualizerAPO\Child APOs 키는 드라이버 재설치 뒤에도 남을 수 있어 쓰지 않는다.)
    /// </summary>
    sealed class DeviceCheck : IDisposable
    {
        const int IntervalMs = 1500;
        const string RenderKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\";
        const string FxPrefix = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},";
        const string DisableEnhancements = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
        const string NoDeviceName = "출력 장치 없음";

        // LFX, GFX, SFX, MFX, EFX
        static readonly string[] FxSlots = { "1", "2", "5", "6", "7" };

        static readonly Guid PreMix = new Guid("EACD2258-FCAC-4FF4-B36D-419E924A6D79");
        static readonly Guid PostMix = new Guid("EC1CC9CE-FAED-4822-828A-82A81A6F018F");

        public event Action Changed;
        public volatile DeviceStatus Current = new DeviceStatus("", "확인 중", ApoState.Unknown);

        readonly Timer timer;
        volatile bool disposed;
        string lastError;

        public DeviceCheck()
        {
            timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Start()
        {
            timer.Change(0, Timeout.Infinite);
        }

        void Tick()
        {
            if (disposed) return;
            try
            {
                DeviceStatus next = ReadDefault();
                if (next.Key != Current.Key)
                {
                    Current = next;
                    EqEngine.Log("출력 장치: " + next.Name + " · " + Label(next.State));
                    var h = Changed;
                    if (h != null) h();
                }
            }
            catch (Exception e)
            {
                EqEngine.Log("출력 장치 표시 실패: " + e.Message);
            }
            // 검사가 겹치지 않게 끝난 뒤에 다음 검사를 예약한다.
            try
            {
                if (!disposed) timer.Change(IntervalMs, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
                // 검사 도중 창이 닫힌 경우: 더 예약할 것이 없다.
            }
        }

        DeviceStatus ReadDefault()
        {
            try
            {
                using (var en = new MMDeviceEnumerator())
                {
                    if (!en.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                        return new DeviceStatus("", NoDeviceName, ApoState.NoDevice);
                    using (MMDevice d = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                    {
                        return new DeviceStatus(d.ID, d.FriendlyName, Inspect(d.ID));
                    }
                }
            }
            catch (Exception e)
            {
                LogOnce("출력 장치 확인 실패: " + e.Message);
                return new DeviceStatus("", "출력 장치", ApoState.Unknown);
            }
        }

        /// <summary>같은 오류가 1.5초마다 진단 기록을 채우지 않게 한 번만 남긴다.</summary>
        void LogOnce(string m)
        {
            if (m == lastError) return;
            lastError = m;
            EqEngine.Log(m);
        }

        /// <summary>장치 하나의 상태를 레지스트리에서 읽는다. 장치 ID 형식은 "{0.0.0.00000000}.{장치 GUID}".</summary>
        ApoState Inspect(string deviceId)
        {
            try
            {
                string guid = deviceId.Substring(deviceId.LastIndexOf('.') + 1);
                using (RegistryKey bk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey dev = bk.OpenSubKey(RenderKey + guid))
                {
                    if (dev == null) return ApoState.Unknown;
                    using (RegistryKey fx = dev.OpenSubKey("FxProperties"))
                    {
                        if (fx == null) return ApoState.NotInstalled;
                        bool found = false;
                        foreach (string slot in FxSlots)
                        {
                            if (IsOurs(fx.GetValue(FxPrefix + slot) as string)) found = true;
                        }
                        if (!found) return ApoState.NotInstalled;
                        object off = fx.GetValue(DisableEnhancements);
                        if (off is int && (int)off != 0) return ApoState.EnhancementsOff;
                        return ApoState.Usable;
                    }
                }
            }
            catch (Exception e)
            {
                LogOnce("APO 설치 확인 실패: " + e.Message);
                return ApoState.Unknown;
            }
        }

        static bool IsOurs(string value)
        {
            Guid g;
            return Guid.TryParse(value, out g) && (g == PreMix || g == PostMix);
        }

        public static string Label(ApoState s)
        {
            switch (s)
            {
                case ApoState.Usable: return "사용 가능";
                case ApoState.NotInstalled: return "적용 불가 (APO 미설치)";
                case ApoState.EnhancementsOff: return "적용 불가 (오디오 향상 기능 꺼짐)";
                case ApoState.NoDevice: return "적용 불가";
                default: return "확인 불가";
            }
        }

        public static string Help(ApoState s)
        {
            switch (s)
            {
                case ApoState.Usable:
                    return "이 출력 장치에 Equalizer APO가 설치되어 있어요.\n"
                           + "방금 설치했다면 PC를 재부팅해야 적용돼요. ASIO·독점 모드로 재생하는 소리에는 적용되지 않아요.";
                case ApoState.NotInstalled:
                    return "이 출력 장치에는 Equalizer APO가 설치되지 않아 EQ를 바꿔도 소리가 변하지 않아요.\n"
                           + "Windows 출력을 '사용 가능' 장치로 바꾸거나, Equalizer APO의 Device Selector(구버전은 Configurator)에서\n"
                           + "이 장치를 체크하고 PC를 재부팅해 주세요.";
                case ApoState.EnhancementsOff:
                    return "Equalizer APO는 설치되어 있지만 Windows의 '오디오 향상 기능'이 꺼져 있어요.\n"
                           + "Windows 소리 설정에서 이 장치의 오디오 향상 기능을 켜 주세요.";
                case ApoState.NoDevice:
                    return "Windows에 사용할 수 있는 출력 장치가 없어요.";
                default:
                    return "Equalizer APO 설치 상태를 읽지 못했어요. '진단 기록'을 확인해 주세요.";
            }
        }

        /// <summary>연결된 모든 출력 장치의 상태(말풍선과 진단 기록용).</summary>
        public string ListText()
        {
            try
            {
                var usable = new List<string>();
                var others = new List<string>();
                using (var en = new MMDeviceEnumerator())
                {
                    foreach (MMDevice d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                    {
                        using (d)
                        {
                            ApoState s = Inspect(d.ID);
                            string line = d.FriendlyName + " · " + Label(s);
                            if (s == ApoState.Usable) usable.Add(line);
                            else others.Add(line);
                        }
                    }
                }
                var sb = new StringBuilder();
                foreach (string l in usable) sb.Append(l).Append("\r\n");
                foreach (string l in others) sb.Append(l).Append("\r\n");
                return sb.Length == 0 ? NoDeviceName : sb.ToString().TrimEnd();
            }
            catch (Exception e)
            {
                return "장치 목록 확인 실패: " + e.Message;
            }
        }

        public void Dispose()
        {
            disposed = true;
            timer.Dispose();
        }
    }
}
