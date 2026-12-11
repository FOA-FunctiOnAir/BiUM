# BiUM.Contract

## 📖 Overview
**BiUM.Contract** defines shared data structures, DTOs, and gRPC service contracts used for communication between microservices.

## 🔑 Key Components

- **Models/Api**: `ApiResponse`, `ApiResponse<T>`, `PaginatedApiResponse<T>`, `ResponseMessage`, `ApiResponseLogSummary`.
- **gRPC (MagicOnion)**: service contracts are C# interfaces serialized with MemoryPack; there are no `.proto` files.

## 📦 Usage

Add this package to any service needing to consume or implement shared contracts.

```bash
dotnet add package BiUM.Contract
```

