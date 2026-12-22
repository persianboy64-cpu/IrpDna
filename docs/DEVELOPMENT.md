# توسعه آریا با VS Code

## دریافت شاخه مستقل

در VS Code کلیدهای Ctrl+Shift+P را بزنید و Git: Clone را انتخاب کنید. آدرس:

`https://github.com/persianboy64-cpu/IrpDna.git`

پس از دریافت مخزن:

```powershell
git fetch origin
git switch contractor-management-system
git pull origin contractor-management-system
```

برای اینکه فقط پروژه آریا در Explorer دیده شود، پوشه ریشه مخزن را باز کنید؛ این شاخه اکنون فقط فایل‌های آریا را در ریشه دارد و دیگر پوشه IRP-V1 لازم نیست.

## افزونه‌های پیشنهادی VS Code

- C# Dev Kit
- GitHub Pull Requests and Issues
- Docker
- PowerShell

## ساخت API

نیازمند .NET 10 SDK و PostgreSQL در دسترس:

```powershell
dotnet restore src/IRP.Api/IRP.Api.csproj
dotnet build src/IRP.Api/IRP.Api.csproj -c Release
```

## ساخت دسکتاپ

روی ویندوز:

```powershell
dotnet restore src/IRP.Desktop/IRP.Desktop.csproj
dotnet build src/IRP.Desktop/IRP.Desktop.csproj -c Release
```

ساخت پروژه به معنی آماده بودن اجرای دسکتاپ نیست؛ اجرای کامل به API منتشرشده، PostgreSQL محلی و WebView2 نیاز دارد.

## توسعه رابط وب

فایل اصلی رابط در:

`src/IRP.Api/wwwroot/index.html`

Service Worker:

`src/IRP.Api/wwwroot/sw.js`

برای مشاهده تغییرات UI می‌توان API را با Docker اجرا کرد و `http://localhost:8080` را در مرورگر باز کرد.

## شاخه کاری و Pull Request

روی شاخه اصلی مستقل مستقیماً تغییر آزمایشی ثبت نکنید:

```powershell
git switch -c feature/short-description
git status
git add .
git commit -m "Describe the change"
git push -u origin feature/short-description
```

سپس در GitHub یک Pull Request به `contractor-management-system` باز کنید. تغییرات فرم‌ها و کنترل‌های قفل‌شده باید با تأیید صریح مالک محصول انجام شوند.

## اسرار و فایل‌های محلی

فایل `.env`، رمزها، توکن‌ها، connection string واقعی، خروجی build، پوشه داده PostgreSQL و گزارش‌های دارای داده حساس را commit نکنید. قبل از push دستور `git status` را بررسی کنید.
