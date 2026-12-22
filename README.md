# سامانه هوشمند مدیریت پیمانکار آریا

سامانه مدیریت عملیات پیمانکاران معدن با رابط فارسی راست‌به‌چپ. این شاخه فقط شامل کدها، ابزارها و مستندات محصول آریا است؛ پروژه‌های افزونه VBA و IRP-Core در آن قرار ندارند.

## وضعیت شاخه مستقل

- شاخه: `contractor-management-system`
- مبنای استخراج: شاخه `windows-lan`، کامیت `c749536fbbbd7f5ec4f88947a3e5499da8f4c76f`
- موتور پایگاه داده برنامه: PostgreSQL؛ ارائه‌دهنده SQLite در runtime برنامه استفاده نمی‌شود.
- این شاخه برای توسعه مستقل ایجاد شده است. ایجاد شاخه به معنی انتشار نسخه جدید یا تأیید نهایی CI نیست.

## قابلیت‌ها

- داشبورد عملیاتی و فیلترهای سال، ماه، دستگاه، مبنا و پله
- ثبت عملیات وزنی، ساعات کارکرد و سوخت
- مدیریت دستگاه‌ها، مالک، پیمانکار، تعرفه‌ها و پله‌ها
- دسته‌بندی مبنا و نگاشت نوع بار/مبدأ/پله/مقصد
- ورود اطلاعات باسکول از Excel با پیش‌نمایش و اعتبارسنجی
- گزارش‌های عملیاتی و ماهانه پیمانکاران و خروجی Excel
- محاسبه کسور حسن انجام کار از تنظیمات شرکت
- کاربران و نقش‌های Admin، Manager، Operator و Viewer
- رابط فارسی RTL، پوسته روشن/تیره و PWA
- نسخه دسکتاپ Windows با WebView2 و حالت میزبان شبکه محلی
- ثبت خطا و سوابق تغییرات؛ فهرست پیگیری در `QUALITY/BUG_REGISTER.md`

## ساختار مخزن

- `src/IRP.Api`: سرویس ASP.NET Core 10، API و رابط وب در `wwwroot`
- `src/IRP.Desktop`: پوسته دسکتاپ Windows Forms و WebView2
- `src/IRP.Bootstrapper`: راه‌انداز و آماده‌سازی پیش‌نیازهای نصب
- `src/IRP.Updater`: ابزار به‌روزرسانی و بازگشت نسخه
- `src/IRP.Diagnostics.Cloud`: دریافت‌کننده تله‌متری و تصاویر آزمون رابط
- `src/IRP.OnlineSetup`: نصب‌کننده نسخه آنلاین
- `installer`: اسکریپت Inno Setup
- `scripts`: نصب PostgreSQL، اعتبارسنجی و تست یکپارچه
- `e2e`: آزمون مرورگر
- `QUALITY`: ثبت خطاها و وضعیت پذیرش

## حالت‌های اجرا

### توسعه وب با Docker

پیش‌نیازها: Docker Desktop و Git. در PowerShell:

```powershell
git clone https://github.com/persianboy64-cpu/IrpDna.git
cd IrpDna
git switch contractor-management-system
Copy-Item .env.example .env
notepad .env
```

در فایل `.env` رمزهای قوی و اختصاصی قرار دهید. سپس:

```powershell
docker compose up --build -d
docker compose ps
docker compose logs -f api
```

رابط وب: http://localhost:8080

برای توقف سرویس‌ها بدون حذف داده‌ها:

```powershell
docker compose down
```

از `docker compose down -v` فقط برای حذف عمدی دیتابیس آزمایشی استفاده کنید.

### ساخت API

از ریشه مخزن:

```powershell
dotnet restore src/IRP.Api/IRP.Api.csproj
dotnet build src/IRP.Api/IRP.Api.csproj -c Release
```

اجرای مستقیم API نیازمند PostgreSQL در دسترس و متغیرهای محیطی معتبر است. تنظیمات نمونه در `src/IRP.Api/appsettings.json` وجود دارد؛ مقادیر کلیدی پیش‌فرض عمداً برای اجرای واقعی نامعتبرند.

### ساخت دسکتاپ

روی Windows با .NET 10 SDK:

```powershell
dotnet restore src/IRP.Desktop/IRP.Desktop.csproj
dotnet build src/IRP.Desktop/IRP.Desktop.csproj -c Release
```

اجرای دسکتاپ از سورس به بسته محلی API منتشرشده، PostgreSQL محلی و WebView2 Runtime نیاز دارد. برای استفاده روزمره از بسته نصب‌شده و آماده‌شده توسط CI استفاده کنید؛ اجرای صرف `dotnet run` جایگزین نصب کامل نیست.

## داده آزمایشی و ورود اولیه

در پایگاه داده تازه، API داده نمونه پایدار شامل ۳۰۰ عملیات وزنی، ۹۰ رکورد ساعت کارکرد و ۹۰ رکورد مصرف سوخت ایجاد می‌کند. این seed فقط در نصب/پایگاه داده خالی اجرا می‌شود و با هر بار راه‌اندازی دوباره تکرار نمی‌شود.

در نصب تازه دسکتاپ، اطلاعات اولیه ورود در راهنمای نصب نسخه منتشرشده درج می‌شود. در محیط Docker، نام کاربری و رمز مدیر از `IRP_ADMIN_USERNAME` و `IRP_ADMIN_PASSWORD` در فایل محلی `.env` دریافت می‌شوند. پس از ورود، رمز اولیه را تغییر دهید.

## دیتابیس و امنیت

- PostgreSQL تنها موتور دیتابیس برنامه است.
- Docker Compose توسعه از PostgreSQL استفاده می‌کند.
- نصب ویندوز، PostgreSQL محلی را آماده می‌کند و رشته اتصال را در مسیر محافظت‌شده ProgramData نگه می‌دارد.
- فایل `.env`، رمزها، توکن‌ها و فایل‌های حاوی اطلاعات اتصال را commit نکنید.
- برای شبکه محلی فقط شبکه Private و پورت موردنیاز را باز کنید؛ برای شبکه‌های غیرقابل‌اعتماد از TLS/VPN استفاده کنید.
- قابلیت‌های پشتیبان‌گیری و بازیابی را پیش از استفاده عملیاتی جداگانه ارزیابی کنید؛ محدودیت‌ها در `docs/ARCHITECTURE.md` آمده است.

## مستندات

- [معماری و فناوری‌ها](docs/ARCHITECTURE.md)
- [نصب و اجرا در ویندوز](docs/INSTALLATION.md)
- [راهنمای توسعه در VS Code](docs/DEVELOPMENT.md)
- [تست و اعتبارسنجی](docs/TESTING.md)
- [عیب‌یابی](docs/TROUBLESHOOTING.md)
- [فرایند نسخه‌بندی و انتشار](docs/RELEASE.md)
- [ثبت خطاها](QUALITY/BUG_REGISTER.md)
- [معماری نسخه ویندوز](WINDOWS-EDITION-ARCHITECTURE.md)
- [برنامه پیاده‌سازی LAN](WINDOWS-LAN-IMPLEMENTATION-PLAN.md)

## وضعیت بهره‌برداری

این پروژه همچنان در مرحله توسعه و اعتبارسنجی است. آزمون میدانی LAN چندکاربره، بازیابی کامل پشتیبان، مهاجرت نسخه‌بندی‌شده دیتابیس و آزمون بار باید پیش از بهره‌برداری واقعی تکمیل شوند. وضعیت هر ایراد و پذیرش آن را از ثبت کیفیت دنبال کنید.
