using System;
using System.Collections.Generic;
using BenchmarkDotNet.Attributes;
using Scriban.Runtime;

namespace Scriban.Benchmarks;

/// <summary>
/// The "parse once, create the context once, render very often" scenario. The values behind the symbols
/// change between renders (the model is mutated before every call), but each symbol always resolves to the same
/// kind of member of the same kind of object.
/// </summary>
[MemoryDiagnoser]
public class BenchRender
{
    private const string TextVars = "{{ title }} - {{ count }} - {{ flag }}";
    private const string TextProp = "Hello {{ user.name }}, you are {{ user.age }}!";
    private const string TextNested = "{{ order.customer.name }} owes {{ order.total }} ({{ order.customer.address.city }})";
    private const string TextScriptObj = "{{ data.first }} {{ data.last }} scored {{ data.score }}";
    private const string TextPipe = "{{ user.name | string.upcase }} {{ user.title | string.truncate 8 }} {{ data.first | string.capitalize }}";
    private const string TextFunc = "{{ format_price order.total }} / {{ greet user.name }} / {{ add order.id 3 }}";
    private const string TextCond = "{{ if order.paid }}Paid{{ else }}Due in {{ order.due_days + 1 }} days{{ end }}";
    private const string TextLoop = "<ul>{{ for item in order.items }}<li>{{ item.name }}: {{ item.qty * item.price }}</li>{{ end }}</ul>";
    private const string TextLoopScript = "{{ for item in items }}{{ item.id }}={{ item.label | string.upcase }};{{ end }}";
    private const string TextAssign = "{{ x = order.total * 2 }}{{ y = x + order.id }}{{ y }} {{ x > 10 ? 'big' : 'small' }}";
    private const string TextMedium =
        "<article><h1>{{ user.name | string.upcase }}</h1><p>{{ user.title }} ({{ user.age }})</p>" +
        "<p>Order #{{ order.id }} for {{ order.customer.name }}: {{ format_price order.total }}</p>" +
        "{{ if order.paid }}<b>Paid</b>{{ else }}<b>Due in {{ order.due_days + 1 }} days</b>{{ end }}" +
        "<ul>{{ for item in order.items }}<li>{{ item.name }} x{{ item.qty }}</li>{{ end }}</ul>" +
        "<footer>{{ site.name }} {{ site.year }} {{ title }}</footer></article>";
    private const string TextEval = "{{ order.total * 1.2 + user.age }}";
    private const string TextEvalCond = "{{ order.paid && user.age > 18 }}";

    private readonly Template _vars = Template.Parse(TextVars);
    private readonly Template _prop = Template.Parse(TextProp);
    private readonly Template _nested = Template.Parse(TextNested);
    private readonly Template _scriptObj = Template.Parse(TextScriptObj);
    private readonly Template _pipe = Template.Parse(TextPipe);
    private readonly Template _func = Template.Parse(TextFunc);
    private readonly Template _cond = Template.Parse(TextCond);
    private readonly Template _loop = Template.Parse(TextLoop);
    private readonly Template _loopScript = Template.Parse(TextLoopScript);
    private readonly Template _assign = Template.Parse(TextAssign);
    private readonly Template _medium = Template.Parse(TextMedium);
    private readonly Template _eval = Template.Parse(TextEval);
    private readonly Template _evalCond = Template.Parse(TextEvalCond);

    private TemplateContext _context = null!;
    private ScriptObject _globals = null!;
    private ScriptObject _data = null!;
    private User _user = null!;
    private Order _order = null!;
    private int _tick;

    [GlobalSetup]
    public void Setup()
    {
        _globals = new ScriptObject();
        _globals.Import(typeof(Funcs));
        _globals.SetValue("title", "Dashboard", false);
        _globals.SetValue("count", 1, false);
        _globals.SetValue("flag", true, false);
        _user = new User { Name = "Alice Smith", Age = 33, Title = "Senior Engineer of Things" };
        _order = new Order
        {
            Id = 1001, Total = 123.45, Paid = false, DueDays = 7,
            Customer = new Customer { Name = "Bob Jones", Address = new Address { City = "Springfield" } },
            Items = new List<Item> { new Item("Widget", 2, 3.5), new Item("Gadget", 1, 10.25), new Item("Gizmo", 5, 1.2) }
        };
        _globals.SetValue("user", _user, true);
        _globals.SetValue("order", _order, true);
        _globals.SetValue("site", new Site(), true);
        _data = new ScriptObject { { "first", "john" }, { "last", "doe" }, { "score", 41 } };
        _globals.SetValue("data", _data, false);
        var items = new ScriptArray();
        for (int i = 0; i < 4; i++) items.Add(new ScriptObject { { "id", i + 1 }, { "label", "item" + i } });
        _globals.SetValue("items", items, false);

        _context = new TemplateContext();
        _context.PushGlobal(_globals);
    }

    /// <summary>Values change on every render.</summary>
    private void Mutate()
    {
        var t = ++_tick;
        _user.Age = 20 + (t & 31);
        _order.Total = 100 + (t & 63) * 0.5;
        _order.Paid = (t & 1) == 0;
        _data["score"] = t & 127;
        _globals["count"] = t & 15;
    }

    private string R(Template t)
    {
        Mutate();
        return t.Render(_context);
    }

    [Benchmark] public string Vars() => R(_vars);
    [Benchmark] public string Prop() => R(_prop);
    [Benchmark] public string Nested() => R(_nested);
    [Benchmark] public string ScriptObj() => R(_scriptObj);
    [Benchmark] public string Pipe() => R(_pipe);
    [Benchmark] public string Func() => R(_func);
    [Benchmark] public string Cond() => R(_cond);
    [Benchmark] public string Loop() => R(_loop);
    [Benchmark] public string LoopScript() => R(_loopScript);
    [Benchmark] public string Assign() => R(_assign);
    [Benchmark] public string Medium() => R(_medium);

    [Benchmark]
    public object? Eval()
    {
        Mutate();
        return _eval.Evaluate(_context);
    }

    [Benchmark]
    public object? EvalCond()
    {
        Mutate();
        return _evalCond.Evaluate(_context);
    }

    public static string Dump(Template t, BenchRender b)
    {
        b.Mutate();
        return t.Render(b._context);
    }

    public sealed class User
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public string Title { get; set; } = "";
    }

    public sealed class Address { public string City { get; set; } = ""; }
    public sealed class Customer { public string Name { get; set; } = ""; public Address Address { get; set; } = null!; }

    public sealed class Item
    {
        public Item(string name, int qty, double price) { Name = name; Qty = qty; Price = price; }
        public string Name { get; }
        public int Qty { get; }
        public double Price { get; }
    }

    public sealed class Order
    {
        public int Id { get; set; }
        public double Total { get; set; }
        public bool Paid { get; set; }
        public int DueDays { get; set; }
        public Customer Customer { get; set; } = null!;
        public List<Item> Items { get; set; } = null!;
    }

    public sealed class Site
    {
        public string Name => "Acme";
        public int Year => 2026;
    }

    public static class Funcs
    {
        public static string FormatPrice(double value) => "$" + value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        public static string Greet(string name) => "Hi " + name;
        public static int Add(int a, int b) => a + b;
    }
}
