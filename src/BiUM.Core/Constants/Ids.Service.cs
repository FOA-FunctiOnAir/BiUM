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

        public static class DeactivateDynamicApiServices
        {
            public static Guid Id = Guid.Parse("01a2a2d2-3e14-7472-a801-237c04d03076");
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

        public static class SubscriptionGetFwHolderEntitlements
        {
            public static Guid Id = Guid.Parse("01a264fb-5b72-7936-a6c2-166919df3284");
        }

        public static class SubscriptionGetFwPackageContents
        {
            public static Guid Id = Guid.Parse("01a264fb-5b76-73a7-9fe2-c4fb421aff32");
        }

        public static class SubscriptionAssignDefaultLicense
        {
            public static Guid Id = Guid.Parse("01a264fb-5b79-7fa0-aabb-b2765ad7dcdf");
        }

        public static class SubscriptionBackfillDefaultLicenses
        {
            public static Guid Id = Guid.Parse("01a264fb-5b7d-7412-9267-c01255ef6080");
        }

        public static class SubscriptionRunLicenseLifecycle
        {
            public static Guid Id = Guid.Parse("01a264fb-5b81-720d-b1de-f05eb10b195a");
        }

        public static class SubscriptionGetFwStorefront
        {
            public static Guid Id = Guid.Parse("01a264fb-5b84-790f-9f88-c5c4cb2599f5");
        }

        public static class SubscriptionGetMyLicense
        {
            public static Guid Id = Guid.Parse("01a264fb-5b88-711e-bfce-cf6335616d43");
        }

        public static class SubscriptionQuoteOrder
        {
            public static Guid Id = Guid.Parse("01a264fb-5b8c-70bc-b37b-3637eafc982d");
        }

        public static class SubscriptionCreateOrder
        {
            public static Guid Id = Guid.Parse("01a264fb-5b90-7351-a860-173e00127ce0");
        }

        public static class SubscriptionStartPayment
        {
            public static Guid Id = Guid.Parse("01a264fb-5b93-7d13-8127-a5fbec9becbb");
        }

        public static class SubscriptionPayTrCallback
        {
            public static Guid Id = Guid.Parse("01a264fb-5b97-7ab2-a4d4-a59d4cc1c67a");
        }

        public static class SubscriptionGetPendingBankTransfers
        {
            public static Guid Id = Guid.Parse("01a264fb-5b9b-728d-a7ef-3955ad6f3f87");
        }

        public static class SubscriptionApproveBankTransfer
        {
            public static Guid Id = Guid.Parse("01a264fb-5b9e-75aa-8f5d-e72b8ae32d3d");
        }

        public static class SubscriptionRejectBankTransfer
        {
            public static Guid Id = Guid.Parse("01a264fb-5ba2-7676-8dfb-594f242e0066");
        }

        public static class SubscriptionActivateFreePackage
        {
            public static Guid Id = Guid.Parse("01a264fb-5ba6-768b-be59-aa91f24d6a48");
        }

        public static class ConfigurationGetFwServiceRoutes
        {
            public static Guid Id = Guid.Parse("01a264fb-5ba9-7d96-a68a-762d3de7f0d2");
        }

        public static class ConfigurationGetFwAccessPointServices
        {
            public static Guid Id = Guid.Parse("01a264fb-5bad-7fdb-a3dd-2f92231f9b0e");
        }

        public static class ConfigurationGetFwUserAccessPoints
        {
            public static Guid Id = Guid.Parse("01a264fb-5bb1-73e3-92f0-2b7d32202a03");
        }

        public static class ConfigurationGetFwClientServices
        {
            public static Guid Id = Guid.Parse("01a264fb-5bb5-70bb-a22e-0a36b9a8cb77");
        }

        public static class ConfigurationGetFwLicensedServices
        {
            public static Guid Id = Guid.Parse("01a264fb-5bb8-7107-89d1-325b0784b3af");
        }

        public static class ConfigurationSaveComponentServiceMap
        {
            public static Guid Id = Guid.Parse("01a264fb-5bbc-70fc-83ab-b66e46f57dd4");
        }
    }
}