using System;

namespace BiUM.Core.Constants;

public partial class Ids
{
    public static class Service
    {
        public static class SaveCrudServices
        {
            public static Guid Id = Guid.Parse("0ca6d366-29c3-480c-95d6-24b120341c98");
        }

        public static class SaveDynamicApiServices
        {
            public static Guid Id = Guid.Parse("01a05cf2-c627-7994-a7d2-31ab0d3993d8");
        }

        public static class PreviewInternalService
        {
            public static Guid Id = Guid.Parse("01a162ee-4335-722a-b9a4-b924ec99ef36");
        }

        public static class ApplyInternalService
        {
            public static Guid Id = Guid.Parse("01a162ee-4340-717b-b44d-64494c7d7828");
        }

        public static class GetServiceCatalogStatuses
        {
            public static Guid Id = Guid.Parse("01a1724d-99c1-7a45-b8ed-06e379e910d9");
        }

        public static class GetServicePreview
        {
            public static Guid Id = Guid.Parse("01a17258-2950-77cf-8455-69fb71db7769");
        }

        public static class AccountingExecute
        {
            public static Guid Id = Guid.Parse("01a1f4d6-575a-7c00-b844-6082a7caba28");
        }

        public static class AccountingExecuteReverse
        {
            public static Guid Id = Guid.Parse("01a1f4f1-f318-77cf-8c3c-6ce2568e5bc7");
        }

        public static class AccountingGetFwEffectiveLedger
        {
            public static Guid Id = Guid.Parse("01a1f5e7-16e9-7705-8771-09941311f483");
        }

        public static class AccountsSaveAccountOperation
        {
            public static Guid Id = Guid.Parse("01a1f4d6-575e-7bda-828a-997b595fd488");
        }

        public static class AccountsReverseAccountOperation
        {
            public static Guid Id = Guid.Parse("01a1f5e7-16e0-7b69-8128-e8c388187c00");
        }

        public static class AccountsIsAccountingDocumentUsed
        {
            public static Guid Id = Guid.Parse("01a1f5e7-16e3-7c5e-9aee-c2b8fb717ce3");
        }

        public static class AccountsIsLedgerUsed
        {
            public static Guid Id = Guid.Parse("01a1f5e7-16e6-75d4-8cb7-23ff570ee047");
        }

        public static class DmsChangeRecordId
        {
            public static Guid Id = Guid.Parse("01a1f5e7-16dd-7e54-b4f9-28b5ef9b7bf9");
        }
    }
}