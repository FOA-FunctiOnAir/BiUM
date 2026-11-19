using System;

namespace BiUM.Core.Constants;

public partial class Ids
{
    public static class Field
    {
        public static class Accounting
        {
            public static readonly Guid ItemId = Guid.Parse("963763f2-3489-4e4d-8ebe-928a9601431b");
            public static readonly Guid ItemType = Guid.Parse("95095e69-e86e-41a3-91f8-2f66ab4938dc");
            public static readonly Guid PostingDate = Guid.Parse("01a1f4d6-5730-7c38-b7b8-463c1704b8d2");
            public static readonly Guid DocumentType = Guid.Parse("39d423d4-36a4-5013-ba9d-bdbef0658a1d");
            public static readonly Guid DocumentNumber = Guid.Parse("01a1f4d6-572e-7140-be88-9b41889f51d9");
            public static readonly Guid Description = Guid.Parse("6c4e802f-9f3c-57e5-a4ce-5b15b89d9b83");
            public static readonly Guid Amount = Guid.Parse("33f1422a-7e3c-5553-9c23-74892095f872");
            public static readonly Guid CurrencyId = Guid.Parse("c8f5c149-6865-5216-892f-89ec04390390");
            public static readonly Guid CurrencyRate = Guid.Parse("01a1f4d6-572b-74f3-b91d-25fc33b24b76");
            public static readonly Guid AccountId = Guid.Parse("5076d96c-45cc-50ff-8c55-7da45252aaf3");
            public static readonly Guid CustomerId = Guid.Parse("28f4b77f-cbd6-5e87-aa30-fade5806f85c");
            public static readonly Guid LedgerId = Guid.Parse("53794f5a-ec1a-5ea3-a934-a7ac8ef8c94b");
            public static readonly Guid BranchId = Guid.Parse("816b1938-a566-5a51-87d1-8ea49fc5119e");
            public static readonly Guid SourceAccountId = Guid.Parse("01a1f4d6-5733-76ca-b24d-0fc5378b0ec2");
            public static readonly Guid SourceCustomerId = Guid.Parse("01a1f4d6-5735-70ee-a35c-24c81089593d");
            public static readonly Guid SourceLedgerId = Guid.Parse("01a1f4d6-5738-7f62-90dc-12373e44e970");
            public static readonly Guid SourceBranchId = Guid.Parse("01a1f4d6-573a-7166-aad0-6c6d16e34152");
            public static readonly Guid SourceAmount = Guid.Parse("01a1f4d6-573d-7e65-adeb-d35c648670d5");
            public static readonly Guid SourceCurrencyId = Guid.Parse("01a1f4d6-573f-75c8-98b8-28ec25780b60");
            public static readonly Guid SourceCurrencyRate = Guid.Parse("01a1f4d6-5742-70b4-846f-7042032e7c0a");
            public static readonly Guid TargetAccountId = Guid.Parse("01a1f4d6-5744-74c1-9b7d-9dce3c5698b0");
            public static readonly Guid TargetCustomerId = Guid.Parse("01a1f4d6-5746-718e-92d2-e85830685d05");
            public static readonly Guid TargetLedgerId = Guid.Parse("01a1f4d6-5749-7a43-8336-ca7ee7350762");
            public static readonly Guid TargetBranchId = Guid.Parse("01a1f4d6-574b-78e8-b9ca-dc3a300d3a48");
            public static readonly Guid TargetAmount = Guid.Parse("01a1f4d6-574e-77e7-a2fa-01808b7fd0e8");
            public static readonly Guid TargetCurrencyId = Guid.Parse("01a1f4d6-5750-703b-8b4a-eff4ecd6ca08");
            public static readonly Guid TargetCurrencyRate = Guid.Parse("01a1f4d6-5752-7b85-8e00-6855e956aa58");
        }

        public static class Bpmn
        {
            public static readonly Guid ResponseMessage = Guid.Parse("71056620-9541-45ea-b6b8-a50f5503a2cf");
            public static readonly Guid ErrorCode = Guid.Parse("01a1f4d6-5754-7e1a-ac6e-9c0e2ef4c850");
            public static readonly Guid ErrorMessage = Guid.Parse("01a1f4d6-5757-717b-b8bf-6fe16cf573f8");
        }

        public static class Dms
        {
            public static readonly Guid TemporaryRecordId = Guid.Parse("01a1f5e7-16da-7036-8a3f-8e7cb6af6beb");
        }
    }
}