# BlueForge

Công cụ portable gọn nhẹ cho **Windows 10/11** giúp đổi tên, phân loại, theo dõi pin và quản lý thiết bị **Bluetooth Classic (`BTHENUM`)** lẫn **Bluetooth LE (`BTHLE`)** trong **đúng 1 file `BlueForge.exe` duy nhất (< 300 KB)**.

> **[Bấm vào đây để tải BlueForge.exe (bản mới nhất)](https://github.com/Erizz0611/BlueForge/releases/latest/download/BlueForge.exe)**
>
> Xem ghi chú phát hành và mã kiểm tra SHA-256 tại [Releases mới nhất](https://github.com/Erizz0611/BlueForge/releases/latest). Không cần cài đặt — chỉ cần tải về và mở chạy trực tiếp trên bất kỳ máy Windows 10/11 nào.

---

## Tính năng chính

- **Quét hợp nhất đa cấu hình phần cứng:** Kết hợp Registry 64-bit (`BTHPORT\Parameters\Devices`), Win32 `BluetoothAPIs.dll` (trên mọi adapter radio) và PnP (`SetupAPI.dll` / `CfgMgr32.dll`). Không phụ thuộc hãng adapter (Intel, Realtek, Qualcomm, MediaTek, USB dongle).
- **Vòng tròn hiển thị pin (`BatteryRing`):** Đọc `DEVPKEY_Bluetooth_Battery` theo cả MAC lẫn `DEVPKEY_Device_ContainerId`, hiển thị xanh lá (`≥ 50%`), vàng (`21–49%`), đỏ (`≤ 20%`) khi thiết bị đang kết nối; khi chỉ ghép nối / ngoại tuyến hoặc không báo pin sẽ hiển thị `—`.
- **Đổi tên & Áp dụng hàng loạt (Batch Apply):** Hỗ trợ đổi tên **Bluetooth Classic (`BTHENUM`)** bền vững bằng `FriendlyName` + `Name` + `BluetoothUpdateDeviceRecord` + `DEVPKEY_Device_FriendlyName`. Tự động sao lưu tên gốc ngay lần đổi đầu tiên; gom thay đổi để bấm **1 nút** khởi động lại `bthserv` (tự đọc động dịch vụ phụ thuộc trên từng máy).
- **Khôi phục tên gốc & Bảo vệ thiết bị BLE:** Khôi phục tên gốc từng thiết bị hoặc toàn bộ chỉ với 1 click. *(Hiện tại, chức năng đổi tên được **tạm khóa** riêng cho thiết bị **BLE** vì Windows 10/11 tự ghi đè tên theo firmware GATT khi kết nối lại — vẫn hỗ trợ xem pin, trạng thái kết nối, sửa phân loại và ghi chú cá nhân cho BLE; cơ chế giữ tên BLE sẽ được cập nhật ở phiên bản sau.)*
- **Nhận diện Hãng & Điều khiển Chống ồn / Xuyên âm / Bình thường (6/10 hãng):** Tự động nhận diện 10 hãng phổ biến (Apple, Samsung, Sony, Soundcore, JBL, Bose, Sennheiser, Logitech, UGREEN, Xiaomi) từ tên gốc của thiết bị (mặc định khóa chỉ đọc, mở khóa bằng công tắc **Cài đặt nâng cao** để chọn lại hãng nếu sai). Hỗ trợ chuyển trực tiếp chế độ **Chống ồn (ANC) / Xuyên âm / Bình thường** qua RFCOMM native (`ws2_32.dll`, không cần driver ngoài) cho **6 hãng**:
  - **Soundcore** (A3959 `R50i NC`/`P30i` & các dòng chuẩn — tham khảo `Oppzippy/OpenSCQ30`).
  - **Sony** (MDR V1/V2: WH/WF-1000XM3/XM4/XM5, LinkBuds, CH720N, ULT — tham khảo `Plutoberth/SonyHeadphonesClient`, `mos9527/SonyHeadphonesClient`).
  - **Samsung** (Galaxy Buds+/Live/Pro/Buds2/Buds2 Pro/FE/Buds3 — tham khảo `timschneeb/GalaxyBudsClient`).
  - **Bose** (BMAP: QC35/QC35 II/QC30, NC700, QC45, QC Headphones/Ultra/Earbuds — tham khảo `Denton-L/based-connect`, `aaronsb/bosectl`).
  - **Sennheiser** (Qualcomm GAIA v3: MOMENTUM 4 / Accentum — tham khảo `Ariazonaa/momentum-control`).
  - **Xiaomi / Redmi** (Redmi Buds 3 Pro → 8 kèm xác thực SAFER+ — tham khảo `Apechi/XiaomayEarbudsWin` / Gadgetbridge).
- **Quản lý nâng cao:** Gỡ ghép nối (có hộp thoại xác nhận liệt kê MAC), Dọn entry MAC rác không tên, **Xuất / Nhập JSON** theo MAC (khi nhập sang máy khác chỉ ghi Registry cho những MAC thực sự có mặt), và lối tắt nhanh sang Bluetooth Settings (để kết nối / ngắt kết nối chuẩn qua Windows), Sound Settings, Devices and Printers.
- **Song ngữ & Theme chuyển nóng:** Chuyển tức thì **Tiếng Việt / English** và **Sáng / Tối** (mặc định theo theme Windows ở lần mở đầu).
- **Tự động cập nhật an toàn (Auto-Update):** Kiểm tra qua file tĩnh `latest.json` trên GitHub Releases (TLS 1.2, không dính rate-limit API), tải `.new`, đối chiếu **SHA-256**, tự đổi tên file đang chạy sang `.old` → khởi chạy bản mới (không dùng script `.bat`/PowerShell tạm) và tự dọn `.old` khi mở lại.
- **Sạch sẽ & Không chạy ngầm:** Đóng cửa sổ là thoát hoàn toàn (0 MB RAM nền, không System Tray). Mọi cấu hình/sao lưu lưu tại `%AppData%\BlueForge\config.json` để thư mục đặt `BlueForge.exe` luôn chỉ có đúng 1 file.

---

## Cách dùng

1. Tải `BlueForge.exe` từ mục **Releases**.
2. Chạy trực tiếp (ứng dụng sẽ xin quyền **Administrator** 1 lần qua UAC để có quyền sửa Registry Bluetooth).
3. Nhấn **Làm mới** nếu vừa ghép nối thiết bị mới.

---

## Build từ mã nguồn (không cần cài Visual Studio hay .NET SDK)

BlueForge biên dịch trực tiếp bằng `csc.exe` (.NET Framework 4.8) có sẵn trên Windows 10/11:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Kết quả xuất ra tại `dist/`:
- `dist/BlueForge.exe` — file portable duy nhất (tích hợp UAC manifest `requireAdministrator`, PerMonitorV2 DPI và icon `BlueForge.ico`).
- `dist/latest.json` — manifest phiên bản kèm mã băm `SHA-256` phục vụ tự cập nhật.

Phát hành bản mới qua GitHub Actions: chỉ cần đẩy tag dạng `v*` (ví dụ `v1.0.1`), workflow `.github/workflows/release.yml` sẽ tự build, kiểm tra kích thước `< 300 KB`, sinh `latest.json` và đăng lên **GitHub Releases**.

---

## Cấu trúc thư mục

```text
├── .github/workflows/release.yml   # CI tự build & publish GitHub Releases khi push tag v*
├── assets/BlueForge.ico            # Icon ứng dụng đa kích cỡ (16/32/48/256px)
├── scripts/generate-icon.ps1       # Script sinh icon vector
├── src/
│   ├── Models/                     # AppConfig, BluetoothDeviceInfo, DeviceBrand, DeviceCategory, UpdateManifest
│   ├── Services/                   # NativeBluetooth, BluetoothService, RfcommClient, AmbientControlService, Protocols/ (6 hãng), ConfigService, ThemeService, LocalizationService, UpdateService
│   ├── Themes/                     # LightTheme.xaml, DarkTheme.xaml, Styles.xaml
│   ├── Localization/               # Strings.vi.xaml, Strings.en.xaml
│   ├── Views/                      # Icons, DeviceInspectorView, DialogWindows, MainWindow
│   ├── App.cs
│   └── AssemblyInfo.cs
├── app.manifest                    # UAC requireAdministrator + PerMonitorV2 DPI
├── build.ps1                       # Build local -> dist/BlueForge.exe + latest.json
├── VERSION                         # Phiên bản hiện tại
└── .gitignore
```

---

## Lưu ý an toàn

- Khi đổi tên, hãy kiểm tra kỹ trước khi bấm **Dọn mục rác MAC** hoặc **Gỡ ghép nối** (app luôn hiện danh sách địa chỉ MAC để bạn xác nhận trước khi xóa).
- Việc bấm **Áp dụng thay đổi (Restart Bluetooth)** sẽ tạm ngắt các thiết bị Bluetooth đang kết nối trong vài giây để Windows 11 Quick Settings cập nhật tên mới.
