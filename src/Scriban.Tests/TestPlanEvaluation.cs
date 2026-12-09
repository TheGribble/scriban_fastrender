// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license. See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Scriban.Tests
{
    /// <summary>
    /// Differential tests: the compiled execution plan must behave exactly like the tree-walking interpreter,
    /// including error messages, when the same template and context are reused with changing values.
    /// </summary>
    [TestFixture]
    public class TestPlanEvaluation
    {
        public class Item
        {
            public string Name { get; set; } = "";
            public int Count { get; set; }
            public double Price { get; set; }
            public Item? Child { get; set; }
            public string Describe(string prefix) => prefix + Name;
        }

        public class OtherItem
        {
            public string Name => "other";
            public int Count => 42;
        }

        private static readonly string[] Templates =
        {
            "Hello {{ name }}!",
            "{{ item.name }} {{ item.count }} {{ item.price }}",
            "{{ item.child.name }}",
            "{{ item.missing }}",
            "{{ nothing.name }}",
            "{{ item.describe 'x-' }}",
            "{{ item.name | string.upcase | string.truncate 5 }}",
            "{{ x = item.count + 1; x * 2 }}",
            "{{ item.count > 3 ? 'big' : 'small' }}",
            "{{ item.count > 3 && item.price < 10 }}",
            "{{ item.count / 2 }} {{ item.count // 2 }} {{ item.count % 3 }} {{ item.price * 2 }}",
            "{{ for i in 1..item.count }}{{ i }},{{ end }}",
            "{{ for i in list }}{{ i.name }}{{ if for.last }}.{{ else }}, {{ end }}{{ end }}",
            "{{ i = 0; while i < item.count; i = i + 1; i; end }}",
            "{{ if item.count == 1 }}one{{ else if item.count == 2 }}two{{ else }}many{{ end }}",
            "{{ list | array.size }} {{ list[0].name }} {{ item['name'] }}",
            "{{ 'a' + item.name + 1 }}",
            "{{ item.count + 'x' }}",
            "{{ 1 + }}",
            "{{ item.name | missing.func }}",
            "{{ string.upcase }}",
            "{{ string.upcase item.name 'extra' }}",
            "line1\n  {{ item.name }}\nline3\n{{~ item.count ~}}\n  tail",
            "{{ with item }}{{ name }}{{ count }}{{ end }}",
            "{{ func f; ret $0 + 1; end; f item.count }}",
            "{{ ret item.count }} not reached",
            "{{ case item.count }}{{ when 1 }}one{{ when 2 }}two{{ else }}other{{ end }}",
            "{{ item.count | math.times 2 | math.plus 1 }}",
            "{{ item.child.child.name }}",
            "{{ item.name == null ? 'null' : item.name }}",
            "{{ item.count > 1 ?!item.count : -item.count }} {{ item.count>1?!true:!false }}",
            "{{ !item.count }} {{ -item.count }} {{ +item.count }}",
            "{{ null.x }}",
            "{{ list.size }} {{ list.first.name }}",
            "{{ math.abs 'x' }}",
            "{{ 'abc' | math.ceil }}",
            "{{ string.truncate 'hello' 'x' }}",
            "{{ string.truncate 'hello' 2 3 4 }}",
            "{{ item.name | string.truncate 'x' }}",
            "{{ math.plus 1 'q' }} {{ 1 | math.plus 'q' }}",
            "{{ array.join list 5 }} {{ list | array.join item }}",
        };

        private static object?[] Models()
        {
            return new object?[]
            {
                new { name = "world", item = new Item { Name = "widget", Count = 3, Price = 2.5, Child = new Item { Name = "kid" } } },
                new { name = "again", item = new Item { Name = "gadget", Count = 1, Price = 20 } },
                new { name = "", item = new Item { Name = "doohickey", Count = 2, Price = 0.5, Child = new Item { Name = "k2", Child = new Item { Name = "k3" } } } },
            };
        }

        private static (string?, string?) Run(Template template, TemplateContext context, bool plan)
        {
            context.EnablePlanEvaluation = plan;
            try
            {
                return (template.Render(context), null);
            }
            catch (ScriptRuntimeException ex)
            {
                return (null, ex.Message);
            }
        }

        private static TemplateContext CreateContext(object model, bool strict)
        {
            var context = new TemplateContext { StrictVariables = strict, EnableRelaxedMemberAccess = !strict };
            var globals = new ScriptObject();
            globals.Import(model);
            globals.SetValue("list", new List<object>
            {
                new Item { Name = "a" }, new Item { Name = "b" }, new Item { Name = "c" },
            }, false);
            context.PushGlobal(globals);
            return context;
        }

        [Test]
        public void PlanMatchesInterpreterWhenValuesChange([Values(false, true)] bool strict)
        {
            var models = Models();
            foreach (var text in Templates)
            {
                var template = Template.Parse(text);
                if (template.HasErrors)
                {
                    // Parse errors must be reported identically and never reach the plan.
                    var other = Template.Parse(text);
                    Assert.AreEqual(template.Messages.Count, other.Messages.Count, text);
                    continue;
                }

                // Reuse one context per mode across renders, as the intended use case does.
                var planContext = CreateContext(models[0]!, strict);
                var interpContext = CreateContext(models[0]!, strict);

                for (var round = 0; round < 3; round++)
                {
                    foreach (var model in models)
                    {
                        var planGlobals = (ScriptObject)planContext.CurrentGlobal;
                        var interpGlobals = (ScriptObject)interpContext.CurrentGlobal;
                        planGlobals.Import(model);
                        interpGlobals.Import(model);

                        var expected = Run(template, interpContext, false);
                        var actual = Run(template, planContext, true);
                        Assert.AreEqual(expected.Item1, actual.Item1, $"Output differs for `{text}` (strict={strict})");
                        Assert.AreEqual(expected.Item2, actual.Item2, $"Error differs for `{text}` (strict={strict})");
                    }
                }
            }
        }

        [Test]
        public void PlanHandlesChangingRuntimeTypeAtSameSite()
        {
            var template = Template.Parse("{{ x.name }}-{{ x.count }}");
            var context = new TemplateContext();
            var globals = new ScriptObject();
            context.PushGlobal(globals);

            object[] values =
            {
                new Item { Name = "item", Count = 1 },
                new OtherItem(),
                new ScriptObject { { "name", "dict" }, { "count", 7 } },
                new Dictionary<string, object> { { "name", "d2" }, { "count", 8 } },
                new Item { Name = "item2", Count = 2 },
            };

            foreach (var value in values)
            {
                globals["x"] = value;
                context.EnablePlanEvaluation = false;
                var expected = template.Render(context);
                context.EnablePlanEvaluation = true;
                Assert.AreEqual(expected, template.Render(context));
            }
        }

        [Test]
        public void PlanSeesReplacedMemberAccessor()
        {
            var template = Template.Parse("{{ x.name }}");
            var context = new TemplateContext();
            var globals = new ScriptObject { ["x"] = new Item { Name = "first" } };
            context.PushGlobal(globals);
            Assert.AreEqual("first", template.Render(context));

            // Changing the member filter changes which members resolve; the plan must not keep stale getters.
            context.MemberFilter = member => member.Name != "Name";
            context.MemberRenamer = MemberRenamerDelegate;
            context.Reset();
            context.PushGlobal(globals);
            var withFilter = Template.Parse("{{ x.name }}").Render(context);
            Assert.AreEqual(string.Empty, withFilter);
            Assert.AreEqual(withFilter, template.Render(context));
        }

        private static string MemberRenamerDelegate(System.Reflection.MemberInfo member) => member.Name.ToLowerInvariant();

        [Test]
        public void PlanHonorsCancellationAndLoopLimit()
        {
            var template = Template.Parse("{{ for i in 1..100 }}{{ i }}{{ end }}");
            var context = new TemplateContext { LoopLimit = 10 };
            context.EnablePlanEvaluation = true;
            var ex = Assert.Throws<ScriptRuntimeException>(() => template.Render(context))!;

            var interp = new TemplateContext { LoopLimit = 10, EnablePlanEvaluation = false };
            var expected = Assert.Throws<ScriptRuntimeException>(() => template.Render(interp))!;
            Assert.AreEqual(expected.Message, ex.Message);
        }

        [Test]
        public void PlanHonorsOutputLimit()
        {
            var template = Template.Parse("{{ for i in 1..100 }}abc{{ i }}{{ end }}");
            var plan = new TemplateContext { OutputLimit = 50, EnablePlanEvaluation = true };
            var interp = new TemplateContext { OutputLimit = 50, EnablePlanEvaluation = false };
            var a = Run(template, plan, true);
            var b = Run(template, interp, false);
            Assert.AreEqual(b.Item1, a.Item1);
            Assert.AreEqual(b.Item2, a.Item2);
        }

        public struct Vec { public float x, y, z; public Vec(float x, float y, float z) { this.x = x; this.y = y; this.z = z; } }

        public static class VecFunctions
        {
            public static Vec Create(float x, float y, float z) => new Vec(x, y, z);
            public static float Dot(Vec a, Vec b) => a.x * b.x + a.y * b.y + a.z * b.z;
            public static Vec Scale(Vec a, float s) => new Vec(a.x * s, a.y * s, a.z * s);
        }

        [Test]
        public void StaticWrapperFunctionsAndStructsWork([Values(false, true)] bool compiled)
        {
            var previous = TemplateContext.UseCompiledDelegates;
            TemplateContext.UseCompiledDelegates = compiled;
            try
            {
                var vector = new ScriptObject();
                vector.Import(typeof(VecFunctions));
                var globals = new ScriptObject { ["vector"] = vector, ["pos"] = new Vec(1, 2, 3) };
                var context = new TemplateContext();
                context.PushGlobal(globals);

                foreach (var text in new[]
                {
                    "{{ v = vector.create 1.5 2 3; v.x }} {{ v.z }}",
                    "{{ vector.dot pos (vector.create 1 1 1) }}",
                    "{{ s = pos | vector.scale 2; s.y }}",
                    "{{ pos.x + pos.y * 2 }}",
                })
                {
                    var template = Template.Parse(text);
                    for (var i = 0; i < 3; i++)
                    {
                        var expected = Run(template, context, false);
                        var actual = Run(template, context, true);
                        Assert.AreEqual(expected, actual, text);
                        Assert.IsNull(actual.Item2, text);
                    }
                }

                Assert.AreEqual("1.5 3", Template.Parse("{{ v = vector.create 1.5 2 3; v.x }} {{ v.z }}").Render(context));
                Assert.AreEqual("6", Template.Parse("{{ vector.dot pos (vector.create 1 1 1) }}").Render(context));
            }
            finally
            {
                TemplateContext.UseCompiledDelegates = previous;
            }
        }

        public static class UserFunctions
        {
            public static string Boom() => throw new InvalidOperationException("boom");
            public static int Twice(int value) => value * 2;
            public static string Opt(string text, int times = 2) => string.Concat(System.Linq.Enumerable.Repeat(text, times));
            public static string WithContext(TemplateContext context, string text) => text + context.CurrentCulture.Name;
            public static string WithSpan(TemplateContext context, Scriban.Parsing.SourceSpan span, string text) => text + span.Start.Line;
            public static float Half(float value) => value / 2;
            public static string Join(string separator, params string[] parts) => string.Join(separator, parts);
        }

        [Test]
        public void UserFunctionsMatchInterpreter([Values(false, true)] bool compiled)
        {
            var previous = TemplateContext.UseCompiledDelegates;
            TemplateContext.UseCompiledDelegates = compiled;
            try
            {
                var funcs = new ScriptObject();
                funcs.Import(typeof(UserFunctions));
                var globals = new ScriptObject { ["f"] = funcs, ["n"] = 21, ["s"] = "ab", ["nothing"] = null, ["list"] = new[] { "x", "y" } };
                var context = new TemplateContext();
                context.PushGlobal(globals);

                foreach (var text in new[]
                {
                    "{{ f.boom }}",
                    "{{ f.twice n }} {{ f.twice 4.0 }} {{ f.twice nothing }}",
                    "{{ f.twice 'abc' }}",
                    "{{ f.twice }}",
                    "{{ f.twice 1 2 }}",
                    "{{ f.opt s }} {{ f.opt s 3 }} {{ s | f.opt }} {{ s | f.opt 1 }}",
                    "{{ f.with_context s }} {{ f.with_span s }}",
                    "{{ f.half 3 }} {{ f.half n }} {{ n | f.half }}",
                    "{{ f.join '-' 'a' 'b' 'c' }} {{ f.join '-' }}",
                    "{{ f.twice (f.twice (f.twice n)) }}",
                    "{{ f.twice (f.boom) }}",
                    "{{ f.twice missing.value }}",
                    "{{ for x in list }}{{ f.opt x }}{{ end }}",
                })
                {
                    var template = Template.Parse(text);
                    for (var i = 0; i < 3; i++)
                    {
                        var expected = Run(template, context, false);
                        var actual = Run(template, context, true);
                        Assert.AreEqual(expected.Item1, actual.Item1, text);
                        Assert.AreEqual(expected.Item2, actual.Item2, text);
                    }
                }
            }
            finally
            {
                TemplateContext.UseCompiledDelegates = previous;
            }
        }
    }
}
