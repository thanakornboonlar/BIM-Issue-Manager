using System;

namespace BIMIssueManager.AddIn.Domain
{
    public enum AppLanguage
    {
        English = 0,
        Thai = 1
    }

    public enum DateCalendarMode
    {
        GregorianCE = 0,
        ThaiSystemBE = 1
    }

    public sealed class AppSettings
    {
        public AppLanguage Language { get; set; } = AppLanguage.English;

        public DateCalendarMode DateCalendarMode { get; set; } = DateCalendarMode.GregorianCE;

        public AppSettings Clone()
        {
            return new AppSettings
            {
                Language = Language,
                DateCalendarMode = DateCalendarMode
            };
        }
    }
}
