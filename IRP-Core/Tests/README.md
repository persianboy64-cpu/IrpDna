# IRP regression tests

فرمول‌های `ValidationFormulas.txt` به‌عنوان فهرست ورودی تست منتقل شده‌اند؛ هنوز در Excel اجرا نشده‌اند.

پس از انتقال کامل ماژول‌های وابسته، تست‌ها باید حداقل این حوزه‌ها را پوشش دهند:

1. تبدیل تاریخ شمسی/میلادی، سال کبیسه، روز هفته و آرایه‌های پویا.
2. `irpGetServices`, `irpGetWeight`, `irpGetWeightAmount`.
3. `irpRate`: تاریخ مؤثر، نرخ عمومی/اختصاصی، کد خالی/دقیق و نرخ موظفی/اضافه‌کاری.
4. `IsTruckType`, `IsDeviceType`, `Devices`.
5. ساعات عادی، اضافه‌کاری و کارکرد خاص.
6. بارگذاری Data Model و Cache.
7. سرعت UDFها روی داده‌های بزرگ و مقایسه با نسخهٔ پایه.

هر نتیجه باید برچسب داشته باشد: `static-reviewed`, `Excel-compiled`, `Excel-tested` یا `performance-measured`. این‌ها معادل یکدیگر نیستند.
