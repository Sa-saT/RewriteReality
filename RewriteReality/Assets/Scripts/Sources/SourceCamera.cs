using System;
using UnityEngine;

namespace RewriteReality
{
    /// <summary>
    /// ライブカメラ入力を取得し Texture として供給する。初期は内蔵/USB カメラ1台。
    /// 将来は Syphon-in などの差し替えも想定（IF 化は必要になった時点で）。
    /// </summary>
    public sealed class SourceCamera : MonoBehaviour
    {
        [Tooltip("使うカメラ名の一部（優先）。空、または見つからなければ Device Index で選ぶ。仮想カメラを使うときもここに名前を書く")]
        [SerializeField] string _deviceName = "FaceTime";
        [Tooltip("名前で決まらないときの番号。仮想カメラ（OBS 等）だった場合は最初の実カメラを使う")]
        [SerializeField] int _deviceIndex = 0;
        [SerializeField] int _requestedWidth = 1920;
        [SerializeField] int _requestedHeight = 1080;
        [SerializeField] int _requestedFps = 60;

        WebCamTexture _webCam;

        /// <summary>現在のカメラ映像（未起動・最初の 1 コマが届くまでは null）。</summary>
        public Texture Texture => _webCam != null && _webCam.width > 16 ? _webCam : null;   // 届く前は 16×16 の仮サイズ

        /// <summary>映像が有効に流れているか。</summary>
        public bool IsPlaying => _webCam != null && _webCam.isPlaying;

        void OnEnable()
        {
            var devices = WebCamTexture.devices;
            if (devices.Length == 0)
            {
                Debug.LogWarning("[SourceCamera] カメラデバイスが見つかりません。");
                return;
            }

            int index = PickDevice(devices, _deviceName, _deviceIndex);
            if (index < 0)
            {
                Debug.LogWarning("[SourceCamera] 実カメラが見つかりません（仮想カメラのみ）。使う場合は Device Name に名前を指定してください。");
                return;
            }
            _webCam = new WebCamTexture(devices[index].name,
                                        _requestedWidth, _requestedHeight, _requestedFps);
            _webCam.Play();
        }

        /// <summary>名前一致 → 番号（仮想カメラなら除外）→ 最初の実カメラ、の順で選ぶ。無ければ -1。</summary>
        public static int PickDevice(WebCamDevice[] devices, string namePart, int index)
        {
            if (!string.IsNullOrEmpty(namePart))
                for (int i = 0; i < devices.Length; i++)
                    if (devices[i].name.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) >= 0) return i;

            index = Mathf.Clamp(index, 0, devices.Length - 1);
            if (!IsVirtual(devices[index])) return index;
            for (int i = 0; i < devices.Length; i++)
                if (!IsVirtual(devices[i])) return i;
            return -1;
        }

        static bool IsVirtual(WebCamDevice d) => d.name.IndexOf("virtual", StringComparison.OrdinalIgnoreCase) >= 0;

        void OnDisable()
        {
            if (_webCam == null) return;
            _webCam.Stop();
            Destroy(_webCam);
            _webCam = null;
        }

        /// <summary>毎フレームの更新フック（WebCamTexture は自走するため現状処理なし）。</summary>
        public void Tick()
        {
            // TODO: デバイス切替・解像度再要求などをここで反映する。
        }
    }
}
