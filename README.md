# LumiZero — Windows 11 Unified Brightness Controller (0%–100%)

Pengatur kecerahan layar Windows 11 ringan (`~140 KB`, standalone `.exe`, tanpa dependensi eksternal) yang menggantikan pengatur kecerahan bawaan agar bisa meredup hingga **0% gelap total (pitch black)**.

## Fitur Utama
- **Kecerahan Terpadu `0% – 100%`**:
  - `30% – 100%`: Mengontrol langsung backlight fisik panel laptop (WMI `WmiMonitorBrightnessMethods`) serta monitor eksternal (DDC/CI).
  - `0% – 29%` (**Ultra-Dim**): Backlight hardware dikunci di `0%`, lalu **DWM Color Matrix** (`Magnification.dll`) meredupkan layar mulus hingga **`0%` hitam pekat total (`0.00`)** mencakup Taskbar, Start Menu, dan semua aplikasi.
  - Tersedia opsi mesin **Layered Overlay** jika ingin OSD tetap terlihat saat `0%`.
- **Hotkey Global di Semua Aplikasi (Tetap Aktif Walau Jendela Ditutup)**:
  - Menggunakan **Kernel `RegisterHotKey`** (bekerja bahkan di atas aplikasi Administrator seperti Task Manager) + fallback `WH_KEYBOARD_LL` + pendengar **HID Consumer Control** untuk tombol kecerahan hardware laptop (`Fn+F6 / Fn+F7`).
  - Menutup jendela (`✕`) hanya menyembunyikan ke **System Tray**.
- **OSD Gaya Windows 11 yang Ringkas**: Indikator mengambang (`220 × 44 px`), tidak mencuri fokus, dengan penanda batas hardware-0% dan warna khusus saat masuk zona Ultra-Dim.
- **Pelindung Mata & Mode Cepat**: Suhu warna `1800K – 6500K`, Jadwal Otomatis Siang/Malam, 8 Mode Cepat (*Jeda, Sehat, Membaca, Malam, Layar 0%, Kantor, Film, Game*), Auto-Start Windows, dan dukungan bahasa **ID / EN**.

## Shortcut Bawaan

| Shortcut | Fungsi |
| :--- | :--- |
| `F6` / `F7` | Kurangi / Naikkan kecerahan (`±5%`, dapat diatur `1%–25%`) |
| `Shift + F6` / `Shift + F7` | Langkah halus `±1%` |
| `Ctrl + Alt + F6` / `F7` | Lebih hangat / Lebih sejuk (`±250K`) |
| `Ctrl + Alt + B` | Toggle cepat layar `0%` gelap total ↔ terang kembali |
| `Ctrl + Alt + P` | Jeda / Lanjutkan filter |
| `Ctrl + Alt + R` | Pemulihan darurat (`65% / 6500K`) |

## Build dari Source
Membutuhkan Windows 10/11 dengan `.NET Framework 4.x` bawaan (tanpa Visual Studio / SDK tambahan):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Hasil kompilasi berada di `dist\LumiZero.exe`.

## Self-Test
```powershell
.\dist\LumiZero.exe --selftest
```
