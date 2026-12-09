---
title: "Fast repeated rendering"
---

## Fast repeated rendering

When a template is parsed once and rendered many times (for example `template.Render(context)` several times a second), Scriban compiles the parsed template into an **execution plan** the first time it is rendered. The plan produces exactly the same output and the same error messages as the interpreter. It is only faster, typically 2x to 3.5x on member access, function calls, pipes and loops.

The plan is on by default. Nothing in your templates or objects needs to change.

### What gets faster

- Variable and member lookups use inline caches keyed on the runtime type, so a symbol that keeps resolving to the same property on the same type skips reflection and dictionary work. Values may change freely between renders, only the *resolution* is cached.
- Calls to built-in and delegate functions avoid argument array allocations and per-call reflection.
- Numeric operators, conditionals, `for` and `while` loop bodies, and text output are specialized.
- Anything the plan does not understand is evaluated by the interpreter, node by node.

### Getting the best results

```csharp
// At load time
var template = Template.Parse(text);
var context = new TemplateContext();
context.PushGlobal(scriptObject);

// At run time, many times per second
scriptObject["price"] = currentPrice;
var output = template.Render(context);   // or template.Evaluate(context)
```

- Reuse the same `Template` and the same `TemplateContext`. The caches live on the template (plan) and the context (member accessors).
- Calling `context.Reset()` or changing the member filter or renamer invalidates the member caches automatically.

### When the interpreter is used instead

The plan is used for synchronous `Render` and `Evaluate` on a plain `TemplateContext`. The interpreter is used for `RenderAsync`/`EvaluateAsync`, for classes derived from `TemplateContext`, and when `TryGetVariable`, `TryGetMember`, `RenderRuntimeException` or `UseScientific` is set.

To force the interpreter, for example when diagnosing a problem, set `context.EnablePlanEvaluation = false`.

### Unity, IL2CPP and AOT runtimes

Compiled getters and function invokers use `System.Linq.Expressions`. On runtimes that can't JIT (IL2CPP, NativeAOT) that is interpreted and slower than reflection, so `TemplateContext.UseCompiledDelegates` defaults to `false` there (it is detected from `RuntimeFeature.IsDynamicCodeCompiled`). Set it yourself, once at startup, if the detection is wrong for your platform. The plan itself, inline caches and pooling work either way.

For functions that need no reflection at all, register typed delegates, for example `DelegateCustomFunction.CreateFunc<float, float, float, Vector3>(Create)`. Importing a static class with `ScriptObject.Import(typeof(...))` works and is plan-accelerated.
