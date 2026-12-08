let\\

\&#x20;   Source = qRates\\

in\\

\&#x20;   Source



let\\

\&#x20;   //==================================================\\

\&#x20;   // 1. منابع\\

\&#x20;   //==================================================\\

\\

\&#x20;   Source = Table.Buffer(qFactFinal),\\

\&#x20;   Devices = Table.Buffer(qDeviceMap),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 2. توابع کمکی\\

\&#x20;   //==================================================\\

\\

\&#x20;   CleanText = (v as any) as text =>\\

\&#x20;       let\\

\&#x20;           T0 = if v = null then "" else Text.From(v),\\

\&#x20;           T1 = Text.Replace(T0, Character.FromNumber(160), " "),\\

\&#x20;           T2 = Text.Replace(T1, "ي", "ی"),\\

\&#x20;           T3 = Text.Replace(T2, "ك", "ک"),\\

\&#x20;           T4 = Text.Replace(T3, Character.FromNumber(8204), ""),\\

\&#x20;           Parts = List.Select(\\

\&#x20;               Text.Split(Text.Trim(T4), " "),\\

\&#x20;               each \\\_ <> ""\\

\&#x20;           )\\

\&#x20;       in\\

\&#x20;           Text.Combine(Parts, " "),\\

\\

\&#x20;   SumStrict = (Values as list) as nullable number =>\\

\&#x20;       let\\

\&#x20;           ValidValues = List.RemoveNulls(Values)\\

\&#x20;       in\\

\&#x20;           if List.Count(ValidValues) <> List.Count(Values) then\\

\&#x20;               null\\

\&#x20;           else if List.IsEmpty(ValidValues) then\\

\&#x20;               null\\

\&#x20;           else\\

\&#x20;               List.Sum(ValidValues),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 3. انتخاب ردیف های وزنی\\

\&#x20;   //==================================================\\

\\

\&#x20;   WeightRows = Table.SelectRows(\\

\&#x20;       Source,\\

\&#x20;       each\\

\&#x20;           [نوع ردیف] = "وزنی"\\

\&#x20;           and [تاریخ] <> null\\

\&#x20;           and CleanText([کد دستگاه]) <> ""\\

\&#x20;           and CleanText([کلید مبنا]) <> ""\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 4. انتخاب ستون های کارکرد وزنی\\

\&#x20;   //==================================================\\

\\

\&#x20;   WeightSelected = Table.SelectColumns(\\

\&#x20;       WeightRows,\\

\&#x20;       {\\

\&#x20;           "تاریخ",\\

\&#x20;           "کد دستگاه",\\

\&#x20;           "کلید مبنا",\\

\&#x20;           "پله",\\

\&#x20;           "تعداد سرویس",\\

\&#x20;           "جمع وزن",\\

\&#x20;           "کارکرد ریالی وزن"\\

\&#x20;       },\\

\&#x20;       MissingField.UseNull\\

\&#x20;   ),\\

\\

\&#x20;   WeightClean = Table.ReplaceErrorValues(\\

\&#x20;       WeightSelected,\\

\&#x20;       {{"پله", null}}\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 5. تجمیع کارکرد وزنی\\

\&#x20;   //==================================================\\

\\

\&#x20;   WeightGrouped = Table.Group(\\

\&#x20;       WeightClean,\\

\&#x20;       {\\

\&#x20;           "تاریخ",\\

\&#x20;           "کد دستگاه",\\

\&#x20;           "کلید مبنا",\\

\&#x20;           "پله"\\

\&#x20;       },\\

\&#x20;       {\\

\&#x20;           {\\

\&#x20;               "تعداد سرویس",\\

\&#x20;               each List.Sum(List.RemoveNulls([تعداد سرویس])),\\

\&#x20;               type number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "جمع وزن",\\

\&#x20;               each List.Sum(List.RemoveNulls([جمع وزن])),\\

\&#x20;               type number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "کارکرد ریالی وزن",\\

\&#x20;               each SumStrict([کارکرد ریالی وزن]),\\

\&#x20;               type nullable number\\

\&#x20;           }\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddType = Table.AddColumn(\\

\&#x20;       WeightGrouped,\\

\&#x20;       "نوع ردیف",\\

\&#x20;       each "وزنی",\\

\&#x20;       type text\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddWorkType = Table.AddColumn(\\

\&#x20;       WeightAddType,\\

\&#x20;       "نوع کارکرد",\\

\&#x20;       each null,\\

\&#x20;       type nullable text\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 6. انتخاب ردیف های ساعتی\\

\&#x20;   //==================================================\\

\\

\&#x20;   HourRows = Table.SelectRows(\\

\&#x20;       Source,\\

\&#x20;       each\\

\&#x20;           [نوع ردیف] = "ساعتی"\\

\&#x20;           and [تاریخ] <> null\\

\&#x20;           and CleanText([کد دستگاه]) <> ""\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 7. انتخاب ستون های عمومی کارکرد ساعتی\\

\&#x20;   //==================================================\\

\\

\&#x20;   HourSelected = Table.SelectColumns(\\

\&#x20;       HourRows,\\

\&#x20;       {\\

\&#x20;           "تاریخ",\\

\&#x20;           "کد دستگاه",\\

\&#x20;           "نوع کارکرد",\\

\&#x20;           "ساعت موظفی",\\

\&#x20;           "مبلغ موظفی",\\

\&#x20;           "ساعت اضافه کاری",\\

\&#x20;           "مبلغ اضافه کاری",\\

\&#x20;           "ساعت کارکرد خاص",\\

\&#x20;           "مبلغ کارکرد خاص",\\

\&#x20;           "جمع کارکرد ریالی ساعت"\\

\&#x20;       },\\

\&#x20;       MissingField.UseNull\\

\&#x20;   ),\\

\\

\&#x20;   HourClean = Table.TransformColumns(\\

\&#x20;       HourSelected,\\

\&#x20;       {\\

\&#x20;           {\\

\&#x20;               "نوع کارکرد",\\

\&#x20;               each CleanText(\\\_),\\

\&#x20;               type text\\

\&#x20;           }\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 8. تجمیع ساعات بر اساس نوع کارکرد\\

\&#x20;   //==================================================\\

\\

\&#x20;   HourGrouped = Table.Group(\\

\&#x20;       HourClean,\\

\&#x20;       {\\

\&#x20;           "تاریخ",\\

\&#x20;           "کد دستگاه",\\

\&#x20;           "نوع کارکرد"\\

\&#x20;       },\\

\&#x20;       {\\

\&#x20;           {\\

\&#x20;               "ساعت موظفی",\\

\&#x20;               each SumStrict([ساعت موظفی]),\\

\&#x20;               type nullable number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "مبلغ موظفی",\\

\&#x20;               each SumStrict([مبلغ موظفی]),\\

\&#x20;               type nullable number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "ساعت اضافه کاری",\\

\&#x20;               each SumStrict([ساعت اضافه کاری]),\\

\&#x20;               type nullable number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "مبلغ اضافه کاری",\\

\&#x20;               each SumStrict([مبلغ اضافه کاری]),\\

\&#x20;               type nullable number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "ساعت کارکرد خاص",\\

\&#x20;               each SumStrict([ساعت کارکرد خاص]),\\

\&#x20;               type nullable number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "مبلغ کارکرد خاص",\\

\&#x20;               each SumStrict([مبلغ کارکرد خاص]),\\

\&#x20;               type nullable number\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "جمع کارکرد ریالی ساعت",\\

\&#x20;               each SumStrict([جمع کارکرد ریالی ساعت]),\\

\&#x20;               type nullable number\\

\&#x20;           }\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 8.1 اصلاح نوع کارکرد عادی\\

\&#x20;   //==================================================\\

\\

\&#x20;   HourFixWorkType = Table.TransformColumns(\\

\&#x20;       HourGrouped,\\

\&#x20;       {\\

\&#x20;           {\\

\&#x20;               "نوع کارکرد",\\

\&#x20;               each if \\\_ = "" then null else \\\_,\\

\&#x20;               type nullable text\\

\&#x20;           }\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   HourAddType = Table.AddColumn(\\

\&#x20;       HourFixWorkType,\\

\&#x20;       "نوع ردیف",\\

\&#x20;       each "ساعتی",\\

\&#x20;       type text\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 9. افزودن ستون های خالی وزنی به ردیف های ساعتی\\

\&#x20;   //==================================================\\

\\

\&#x20;   HourAddBase = Table.AddColumn(\\

\&#x20;       HourAddType,\\

\&#x20;       "کلید مبنا",\\

\&#x20;       each null,\\

\&#x20;       type nullable text\\

\&#x20;   ),\\

\\

\&#x20;   HourAddPella = Table.AddColumn(\\

\&#x20;       HourAddBase,\\

\&#x20;       "پله",\\

\&#x20;       each null,\\

\&#x20;       Int64.Type\\

\&#x20;   ),\\

\\

\&#x20;   HourAddServices = Table.AddColumn(\\

\&#x20;       HourAddPella,\\

\&#x20;       "تعداد سرویس",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   HourAddWeight = Table.AddColumn(\\

\&#x20;       HourAddServices,\\

\&#x20;       "جمع وزن",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   HourAddWeightMoney = Table.AddColumn(\\

\&#x20;       HourAddWeight,\\

\&#x20;       "کارکرد ریالی وزن",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 10. افزودن ستون های خالی ساعتی به ردیف های وزنی\\

\&#x20;   //==================================================\\

\\

\&#x20;   WeightAddRegularHours = Table.AddColumn(\\

\&#x20;       WeightAddWorkType,\\

\&#x20;       "ساعت موظفی",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddRegularMoney = Table.AddColumn(\\

\&#x20;       WeightAddRegularHours,\\

\&#x20;       "مبلغ موظفی",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddExtraHours = Table.AddColumn(\\

\&#x20;       WeightAddRegularMoney,\\

\&#x20;       "ساعت اضافه کاری",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddExtraMoney = Table.AddColumn(\\

\&#x20;       WeightAddExtraHours,\\

\&#x20;       "مبلغ اضافه کاری",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddSpecialHours = Table.AddColumn(\\

\&#x20;       WeightAddExtraMoney,\\

\&#x20;       "ساعت کارکرد خاص",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddSpecialMoney = Table.AddColumn(\\

\&#x20;       WeightAddSpecialHours,\\

\&#x20;       "مبلغ کارکرد خاص",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   WeightAddHourMoney = Table.AddColumn(\\

\&#x20;       WeightAddSpecialMoney,\\

\&#x20;       "جمع کارکرد ریالی ساعت",\\

\&#x20;       each null,\\

\&#x20;       type nullable number\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 11. یکسان سازی ساختار دو گروه\\

\&#x20;   //==================================================\\

\\

\&#x20;   OutputColumns = {\\

\&#x20;       "تاریخ",\\

\&#x20;       "کد دستگاه",\\

\&#x20;       "کلید مبنا",\\

\&#x20;       "پله",\\

\&#x20;       "نوع ردیف",\\

\&#x20;       "نوع کارکرد",\\

\&#x20;       "تعداد سرویس",\\

\&#x20;       "جمع وزن",\\

\&#x20;       "کارکرد ریالی وزن",\\

\&#x20;       "ساعت موظفی",\\

\&#x20;       "مبلغ موظفی",\\

\&#x20;       "ساعت اضافه کاری",\\

\&#x20;       "مبلغ اضافه کاری",\\

\&#x20;       "ساعت کارکرد خاص",\\

\&#x20;       "مبلغ کارکرد خاص",\\

\&#x20;       "جمع کارکرد ریالی ساعت"\\

\&#x20;   },\\

\\

\&#x20;   WeightOutput = Table.SelectColumns(\\

\&#x20;       WeightAddHourMoney,\\

\&#x20;       OutputColumns,\\

\&#x20;       MissingField.UseNull\\

\&#x20;   ),\\

\\

\&#x20;   HourOutput = Table.SelectColumns(\\

\&#x20;       HourAddWeightMoney,\\

\&#x20;       OutputColumns,\\

\&#x20;       MissingField.UseNull\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 12. ترکیب ردیف های وزنی و ساعتی\\

\&#x20;   //==================================================\\

\\

\&#x20;   Combined = Table.Combine(\\

\&#x20;       {\\

\&#x20;           WeightOutput,\\

\&#x20;           HourOutput\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 13. آماده سازی مشخصات دستگاه\\

\&#x20;   //==================================================\\

\\

\&#x20;   DeviceSelected = Table.SelectColumns(\\

\&#x20;       Devices,\\

\&#x20;       {\\

\&#x20;           "کد یکتا",\\

\&#x20;           "پیمانکار",\\

\&#x20;           "نوع",\\

\&#x20;           "IsWeightCarrier"\\

\&#x20;       },\\

\&#x20;       MissingField.UseNull\\

\&#x20;   ),\\

\\

\&#x20;   DeviceKey = Table.AddColumn(\\

\&#x20;       DeviceSelected,\\

\&#x20;       "\\\_\\\_DeviceKey",\\

\&#x20;       each CleanText([کد یکتا]),\\

\&#x20;       type text\\

\&#x20;   ),\\

\\

\&#x20;   DeviceValid = Table.SelectRows(\\

\&#x20;       DeviceKey,\\

\&#x20;       each [\\\_\\\_DeviceKey] <> ""\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 14. تجمیع مشخصات دستگاه بر اساس کد یکتا\\

\&#x20;   //==================================================\\

\\

\&#x20;   DeviceGrouped = Table.Group(\\

\&#x20;       DeviceValid,\\

\&#x20;       {"\\\_\\\_DeviceKey"},\\

\&#x20;       {\\

\&#x20;           {\\

\&#x20;               "پیمانکار",\\

\&#x20;               each\\

\&#x20;                   let\\

\&#x20;                       Values = List.Select(\\

\&#x20;                           List.Transform(\\

\&#x20;                               [پیمانکار],\\

\&#x20;                               each CleanText(\\\_)\\

\&#x20;                           ),\\

\&#x20;                           each \\\_ <> ""\\

\&#x20;                       )\\

\&#x20;                   in\\

\&#x20;                       if List.Count(Values) = 0 then\\

\&#x20;                           null\\

\&#x20;                       else\\

\&#x20;                           List.First(Values),\\

\&#x20;               type nullable text\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "نوع دستگاه",\\

\&#x20;               each\\

\&#x20;                   let\\

\&#x20;                       Values = List.Select(\\

\&#x20;                           List.Transform(\\

\&#x20;                               [نوع],\\

\&#x20;                               each CleanText(\\\_)\\

\&#x20;                           ),\\

\&#x20;                           each \\\_ <> ""\\

\&#x20;                       )\\

\&#x20;                   in\\

\&#x20;                       if List.Count(Values) = 0 then\\

\&#x20;                           null\\

\&#x20;                       else\\

\&#x20;                           List.First(Values),\\

\&#x20;               type nullable text\\

\&#x20;           },\\

\&#x20;           {\\

\&#x20;               "IsWeightCarrier",\\

\&#x20;               each\\

\&#x20;                   List.AnyTrue(\\

\&#x20;                       List.Transform(\\

\&#x20;                           [IsWeightCarrier],\\

\&#x20;                           each \\\_ = true\\

\&#x20;                       )\\

\&#x20;                   ),\\

\&#x20;               type logical\\

\&#x20;           }\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 15. آماده سازی کلید دستگاه در اطلاعات کارکرد\\

\&#x20;   //==================================================\\

\\

\&#x20;   AddDeviceKey = Table.AddColumn(\\

\&#x20;       Combined,\\

\&#x20;       "\\\_\\\_DeviceKey",\\

\&#x20;       each CleanText([کد دستگاه]),\\

\&#x20;       type text\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 16. اتصال اطلاعات دستگاه\\

\&#x20;   //==================================================\\

\\

\&#x20;   DeviceJoin = Table.NestedJoin(\\

\&#x20;       AddDeviceKey,\\

\&#x20;       {"\\\_\\\_DeviceKey"},\\

\&#x20;       DeviceGrouped,\\

\&#x20;       {"\\\_\\\_DeviceKey"},\\

\&#x20;       "\\\_\\\_DeviceInfo",\\

\&#x20;       JoinKind.LeftOuter\\

\&#x20;   ),\\

\\

\&#x20;   DeviceExpand = Table.ExpandTableColumn(\\

\&#x20;       DeviceJoin,\\

\&#x20;       "\\\_\\\_DeviceInfo",\\

\&#x20;       {\\

\&#x20;           "پیمانکار",\\

\&#x20;           "نوع دستگاه",\\

\&#x20;           "IsWeightCarrier"\\

\&#x20;       },\\

\&#x20;       {\\

\&#x20;           "پیمانکار",\\

\&#x20;           "نوع دستگاه",\\

\&#x20;           "IsWeightCarrier"\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 17. مقداردهی FALSE برای دستگاه های فاقد مشخصات\\

\&#x20;   //==================================================\\

\\

\&#x20;   FixWeightCarrier = Table.TransformColumns(\\

\&#x20;       DeviceExpand,\\

\&#x20;       {\\

\&#x20;           {\\

\&#x20;               "IsWeightCarrier",\\

\&#x20;               each if \\\_ = null then false else \\\_,\\

\&#x20;               type logical\\

\&#x20;           }\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   RemoveHelper = Table.RemoveColumns(\\

\&#x20;       FixWeightCarrier,\\

\&#x20;       {"\\\_\\\_DeviceKey"}\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 18. ترتیب ستون ها\\

\&#x20;   //==================================================\\

\\

\&#x20;   Reordered = Table.ReorderColumns(\\

\&#x20;       RemoveHelper,\\

\&#x20;       {\\

\&#x20;           "تاریخ",\\

\&#x20;           "کد دستگاه",\\

\&#x20;           "کلید مبنا",\\

\&#x20;           "پله",\\

\&#x20;           "نوع ردیف",\\

\&#x20;           "نوع کارکرد",\\

\&#x20;           "تعداد سرویس",\\

\&#x20;           "جمع وزن",\\

\&#x20;           "کارکرد ریالی وزن",\\

\&#x20;           "ساعت موظفی",\\

\&#x20;           "مبلغ موظفی",\\

\&#x20;           "ساعت اضافه کاری",\\

\&#x20;           "مبلغ اضافه کاری",\\

\&#x20;           "ساعت کارکرد خاص",\\

\&#x20;           "مبلغ کارکرد خاص",\\

\&#x20;           "جمع کارکرد ریالی ساعت",\\

\&#x20;           "پیمانکار",\\

\&#x20;           "نوع دستگاه",\\

\&#x20;           "IsWeightCarrier"\\

\&#x20;       },\\

\&#x20;       MissingField.UseNull\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 19. نوع داده ها\\

\&#x20;   //==================================================\\

\\

\&#x20;   ReplacePellaErrors = Table.ReplaceErrorValues(\\

\&#x20;       Reordered,\\

\&#x20;       {{"پله", null}}\\

\&#x20;   ),\\

\\

\&#x20;   Typed = Table.TransformColumnTypes(\\

\&#x20;       ReplacePellaErrors,\\

\&#x20;       {\\

\&#x20;           {"تاریخ", type date},\\

\&#x20;           {"کد دستگاه", type text},\\

\&#x20;           {"کلید مبنا", type text},\\

\&#x20;           {"پله", Int64.Type},\\

\&#x20;           {"نوع ردیف", type text},\\

\&#x20;           {"نوع کارکرد", type text},\\

\&#x20;           {"تعداد سرویس", type number},\\

\&#x20;           {"جمع وزن", type number},\\

\&#x20;           {"کارکرد ریالی وزن", type number},\\

\&#x20;           {"ساعت موظفی", type number},\\

\&#x20;           {"مبلغ موظفی", type number},\\

\&#x20;           {"ساعت اضافه کاری", type number},\\

\&#x20;           {"مبلغ اضافه کاری", type number},\\

\&#x20;           {"ساعت کارکرد خاص", type number},\\

\&#x20;           {"مبلغ کارکرد خاص", type number},\\

\&#x20;           {"جمع کارکرد ریالی ساعت", type number},\\

\&#x20;           {"پیمانکار", type text},\\

\&#x20;           {"نوع دستگاه", type text},\\

\&#x20;           {"IsWeightCarrier", type logical}\\

\&#x20;       }\\

\&#x20;   ),\\

\\

\&#x20;   //==================================================\\

\&#x20;   // 20. مرتب سازی\\

\&#x20;   //==================================================\\

\\

\&#x20;   Result = Table.Sort(\\

\&#x20;       Typed,\\

\&#x20;       {\\

\&#x20;           {"تاریخ", Order.Ascending},\\

\&#x20;           {"کد دستگاه", Order.Ascending},\\

\&#x20;           {"نوع ردیف", Order.Ascending},\\

\&#x20;           {"کلید مبنا", Order.Ascending},\\

\&#x20;           {"پله", Order.Ascending},\\

\&#x20;           {"نوع کارکرد", Order.Ascending}\\

\&#x20;       }\\

\&#x20;   )\\

in\\

\&#x20;   Result