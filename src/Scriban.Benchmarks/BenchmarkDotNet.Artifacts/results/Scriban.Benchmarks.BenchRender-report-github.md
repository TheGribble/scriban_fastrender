```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Core i7-8550U CPU 1.80GHz (Max: 3.40GHz) (Kaby Lake R), 1 CPU, 8 logical and 4 physical cores
.NET SDK 10.0.201
  [Host]   : .NET 10.0.5 (10.0.5, 10.0.526.15411), X64 RyuJIT x86-64-v3
  ShortRun : .NET 10.0.5 (10.0.5, 10.0.526.15411), X64 RyuJIT x86-64-v3

Job=ShortRun  IterationCount=3  LaunchCount=1  
WarmupCount=3  

```
| Method     | Mean       | Error       | StdDev    | Gen0   | Allocated |
|----------- |-----------:|------------:|----------:|-------:|----------:|
| Vars       |   320.4 ns |   104.89 ns |   5.75 ns | 0.0267 |     112 B |
| Prop       |   321.0 ns |   169.68 ns |   9.30 ns | 0.0381 |     160 B |
| Nested     |   512.7 ns |   178.16 ns |   9.77 ns | 0.0467 |     196 B |
| ScriptObj  |   390.2 ns |    39.38 ns |   2.16 ns | 0.0262 |     111 B |
| Pipe       | 1,021.1 ns |    13.55 ns |   0.74 ns | 0.0572 |     240 B |
| Func       | 1,048.1 ns |   194.51 ns |  10.66 ns | 0.0896 |     376 B |
| Cond       |   277.4 ns |    83.48 ns |   4.58 ns | 0.0324 |     136 B |
| Loop       | 1,708.2 ns |   137.59 ns |   7.54 ns | 0.1431 |     600 B |
| LoopScript | 2,221.0 ns | 2,451.70 ns | 134.39 ns | 0.0839 |     360 B |
| Assign     |   648.1 ns |    55.60 ns |   3.05 ns | 0.0515 |     216 B |
| Medium     | 3,332.5 ns | 1,754.20 ns |  96.15 ns | 0.2480 |    1040 B |
| Eval       |   231.8 ns |   110.26 ns |   6.04 ns | 0.0343 |     144 B |
| EvalCond   |   186.9 ns |    70.22 ns |   3.85 ns | 0.0200 |      84 B |
