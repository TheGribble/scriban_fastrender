```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Core i7-8550U CPU 1.80GHz (Max: 3.29GHz) (Kaby Lake R), 1 CPU, 8 logical and 4 physical cores
.NET SDK 10.0.201
  [Host]   : .NET 10.0.5 (10.0.5, 10.0.526.15411), X64 RyuJIT x86-64-v3
  ShortRun : .NET 10.0.5 (10.0.5, 10.0.526.15411), X64 RyuJIT x86-64-v3

Job=ShortRun  IterationCount=3  LaunchCount=1  
WarmupCount=3  

```
| Method       | Mean       | Error       | StdDev   | Gen0     | Gen1    | Gen2    | Allocated  |
|------------- |-----------:|------------:|---------:|---------:|--------:|--------:|-----------:|
| Scriban      |   958.7 μs |   493.85 μs | 27.07 μs |  31.2500 | 31.2500 | 31.2500 |  226.29 KB |
| ScribanAsync | 2,078.7 μs | 1,251.13 μs | 68.58 μs |  31.2500 | 31.2500 | 31.2500 |  226.53 KB |
| DotLiquid    | 2,465.3 μs |   405.39 μs | 22.22 μs | 710.9375 | 50.7813 | 27.3438 | 2984.29 KB |
| Stubble      | 1,244.4 μs |   823.54 μs | 45.14 μs | 656.2500 | 85.9375 | 27.3438 | 2766.13 KB |
| Handlebars   |   405.5 μs |   359.49 μs | 19.71 μs |  55.1758 | 27.3438 | 27.3438 |  236.05 KB |
| Cottle       |   163.4 μs |    66.47 μs |  3.64 μs |  26.6113 |  2.1973 |       - |  109.53 KB |
| Fluid        |   205.8 μs |   153.50 μs |  8.41 μs |  21.7285 |       - |       - |   90.06 KB |
