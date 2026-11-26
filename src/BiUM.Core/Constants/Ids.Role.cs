using System;

namespace BiUM.Core.Constants;

public static partial class Ids
{
    public static class Role
    {
        public static class GlobalUser
        {
            public static Guid Id = Guid.Parse("019f4c5e-0aca-70c7-b616-49e1c9aa1923");
        }

        public static class Admin
        {
            public static Guid Id = Guid.Parse("01a21507-3105-71ed-b76a-c89f6f61ae27");
        }

        public static class Type
        {
            public static Guid Id = Guid.Parse("01a042d7-fdb2-73a5-ad4f-44695bbb97e1");

            public static class Values
            {
                public static Guid Student = Guid.Parse("01a042d8-00ae-7d42-9ca2-f1c7129049ce");
                public static Guid Coach = Guid.Parse("01a042d8-826c-7b7e-9b24-e3a5fe70d2fb");
                public static Guid Admin = Guid.Parse("01a042e7-19fe-73e8-9dbb-eb0c64eae2e9");
                public static Guid Parent = Guid.Parse("01a042e9-f559-7c72-8d9f-cae78048be44");
                public static Guid GlobalUser = Guid.Parse("01a0432e-d05f-7777-9526-29a22ca0c784");
            }
        }
    }
}