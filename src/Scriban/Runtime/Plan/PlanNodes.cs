// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Scriban.Parsing;
using Scriban.Syntax;

namespace Scriban.Runtime.Plan
{
    /// <summary>
    /// A node of an execution plan. A plan is a tree of these nodes built once from the syntax tree of a parsed
    /// template, that evaluates the template with the same semantics as the syntax tree interpreter but with
    /// much less per-node overhead (no per-node bookkeeping, resolved targets cached, no temporary allocations).
    /// Anything the plan does not know how to run is delegated to the interpreter node by node, so a plan can
    /// always be built.
    /// </summary>
    internal abstract class PlanNode
    {
        protected PlanNode(ScriptNode node)
        {
            Node = node;
        }

        public readonly ScriptNode Node;

        /// <summary>Evaluates the node like <c>TemplateContext.Evaluate(node)</c> would.</summary>
        public abstract object? Eval(TemplateContext c);

        /// <summary>
        /// Evaluates the node like <c>TemplateContext.Evaluate(node, aliasReturnedFunction: true)</c>: a function
        /// found as the final value is returned as is instead of being called.
        /// </summary>
        public virtual object? EvalAlias(TemplateContext c)
        {
            return c.Evaluate(Node, true);
        }
    }

    /// <summary>Runs a node with the interpreter.</summary>
    internal sealed class InterpretedNode : PlanNode
    {
        public InterpretedNode(ScriptNode node) : base(node)
        {
        }

        public override object? Eval(TemplateContext c)
        {
            return c.Evaluate(Node);
        }
    }

    internal sealed class LiteralNode : PlanNode
    {
        private readonly object? _value;

        public LiteralNode(ScriptLiteral node) : base(node)
        {
            _value = node.Value;
        }

        public override object? Eval(TemplateContext c) => _value;

        public override object? EvalAlias(TemplateContext c) => _value;
    }

    internal sealed class VariableNode : PlanNode
    {
        private readonly ScriptVariable _variable;

        public VariableNode(ScriptVariable node) : base(node)
        {
            _variable = node;
        }

        // The type of the last value that was not a function: checking an object against an interface is slow
        // (a boxed int implements dozens of them), comparing types is not.
        private Type? _lastPlainType;

        public override object? Eval(TemplateContext c)
        {
            var value = c.GetValueFast(_variable);
            if (value is not null)
            {
                var type = value.GetType();
                if (!ReferenceEquals(type, _lastPlainType))
                {
                    if (value is IScriptCustomFunction)
                    {
                        return c.PlanAutoCall(Node, value);
                    }
                    _lastPlainType = type;
                }
            }
            return value;
        }

        public override object? EvalAlias(TemplateContext c)
        {
            return c.GetValueFast(_variable);
        }
    }

    internal sealed class NestedNode : PlanNode
    {
        private readonly PlanNode _inner;

        public NestedNode(ScriptNestedExpression node, PlanNode inner) : base(node)
        {
            _inner = inner;
        }

        private Type? _lastPlainType;

        public override object? Eval(TemplateContext c)
        {
            var value = _inner.Eval(c);
            if (value is not null)
            {
                var type = value.GetType();
                if (!ReferenceEquals(type, _lastPlainType))
                {
                    if (value is IScriptCustomFunction)
                    {
                        return c.PlanAutoCall(Node, value);
                    }
                    _lastPlainType = type;
                }
            }
            return value;
        }
    }

    internal sealed class MemberNode : PlanNode
    {
        private sealed class CacheEntry
        {
            public TemplateContext? Context;
            public Type? Type;
            public int Epoch;
            public IObjectAccessor? Accessor;
            public Func<object, object?>? Getter;
            public bool IsScriptObject;
        }

        private readonly ScriptMemberExpression _member;
        private readonly PlanNode _target;
        private readonly string _name;
        private readonly SourceSpan _memberSpan;
        private readonly bool _isQuestionDot;
        private CacheEntry? _cache;

        public MemberNode(ScriptMemberExpression node, PlanNode target) : base(node)
        {
            _member = node;
            _target = target;
            _name = node.Member!.Name;
            _memberSpan = node.Member.Span;
            _isQuestionDot = node.DotToken.TokenType == TokenType.QuestionDot;
        }

        private Type? _lastPlainType;

        public override object? Eval(TemplateContext c)
        {
            var value = Get(c, _target.Eval(c));
            if (value is not null)
            {
                var type = value.GetType();
                if (!ReferenceEquals(type, _lastPlainType))
                {
                    if (value is IScriptCustomFunction)
                    {
                        return c.PlanAutoCall(Node, value);
                    }
                    _lastPlainType = type;
                }
            }
            return value;
        }

        public override object? EvalAlias(TemplateContext c)
        {
            return Get(c, _target.Eval(c));
        }

        private object? Get(TemplateContext c, object? target)
        {
            if (target is null)
            {
                return NullTarget(c);
            }

            var type = target.GetType();
            object? value;
            if (type == typeof(ScriptObject))
            {
                if (((ScriptObject)target).Store.TryGetValue(_name, out var internalValue))
                {
                    return internalValue.Value;
                }
                return Missing(c, target);
            }

            var entry = _cache;
            if (entry is null || entry.Type != type || !ReferenceEquals(entry.Context, c) || entry.Epoch != c.AccessorEpoch)
            {
                entry = Refresh(c, target, type);
            }

            if (entry.Getter is not null)
            {
                return entry.Getter(target);
            }

            if (entry.IsScriptObject)
            {
                if (((IScriptObject)target).TryGetValue(c, _memberSpan, _name, out value))
                {
                    return value;
                }
            }
            else if (entry.Accessor!.TryGetValue(c, _memberSpan, target, _name, out value))
            {
                return value;
            }

            return Missing(c, target);
        }

        private CacheEntry Refresh(TemplateContext c, object target, Type type)
        {
            var accessor = c.GetMemberAccessor(target);
            var entry = new CacheEntry
            {
                Context = c,
                Type = type,
                Epoch = c.AccessorEpoch,
                Accessor = accessor,
                IsScriptObject = accessor is Accessors.ScriptObjectAccessor
            };
            if (accessor is Accessors.TypedObjectAccessor typed && accessor.GetType() == typeof(Accessors.TypedObjectAccessor))
            {
                entry.Getter = typed.GetFastGetter(_name);
            }
            _cache = entry;
            return entry;
        }

        private object? NullTarget(TemplateContext c)
        {
            if (c.EnableRelaxedMemberAccess == false && !_isQuestionDot)
            {
                throw new ScriptRuntimeException(_memberSpan, $"Object `{_member.Target}` is null. Cannot access member: {_member}"); // unit test: 131-member-accessor-error1.txt
            }

            if (c.EnableRelaxedTargetAccess || _isQuestionDot)
            {
                return null;
            }

            throw new ScriptRuntimeException(_memberSpan, $"Cannot get the member {_member} for a null object.");
        }

        private object? Missing(TemplateContext c, object target)
        {
            object? value = null;
            var result = c.TryGetMember?.Invoke(c, _memberSpan, target, _name, out value);
            if (!c.EnableRelaxedMemberAccess && (!result.HasValue || !result.Value))
            {
                throw new ScriptRuntimeException(_memberSpan, $"Cannot get member with name {_name}."); // unit test: 132-member-accessor-error2.txt
            }
            return value;
        }
    }

    internal sealed class ConditionalNode : PlanNode
    {
        private readonly PlanNode _condition;
        private readonly PlanNode _then;
        private readonly PlanNode _else;
        private readonly SourceSpan _conditionSpan;

        public ConditionalNode(ScriptConditionalExpression node, PlanNode condition, PlanNode then, PlanNode @else) : base(node)
        {
            _condition = condition;
            _then = then;
            _else = @else;
            _conditionSpan = node.Condition!.Span;
        }

        public override object? Eval(TemplateContext c)
        {
            var value = _condition.Eval(c);
            return c.ToBool(_conditionSpan, value) ? _then.Eval(c) : _else.Eval(c);
        }
    }

    internal sealed class UnaryNode : PlanNode
    {
        private readonly PlanNode _right;
        private readonly ScriptUnaryOperator _operator;
        private readonly SourceSpan _rightSpan;

        public UnaryNode(ScriptUnaryExpression node, PlanNode right) : base(node)
        {
            _right = right;
            _operator = node.Operator;
            _rightSpan = node.Right!.Span;
        }

        public override object? Eval(TemplateContext c)
        {
            var value = _right.Eval(c);
            if (_operator == ScriptUnaryOperator.Not && value is bool b)
            {
                return b ? BoxHelperFalse : BoxHelperTrue;
            }
            return ScriptUnaryExpression.Evaluate(c, _rightSpan, _operator, value);
        }

        private static readonly object BoxHelperTrue = true;
        private static readonly object BoxHelperFalse = false;
    }

    internal sealed class BinaryNode : PlanNode
    {
        private readonly PlanNode _left;
        private readonly PlanNode _right;
        private readonly ScriptBinaryOperator _operator;
        private readonly SourceSpan _span;
        private readonly SourceSpan _leftSpan;
        private readonly SourceSpan _rightSpan;

        public BinaryNode(ScriptBinaryExpression node, PlanNode left, PlanNode right) : base(node)
        {
            _left = left;
            _right = right;
            _operator = node.Operator;
            _span = node.OperatorToken?.Span ?? node.Span;
            _leftSpan = node.Left!.Span;
            _rightSpan = node.Right!.Span;
        }

        public override object? Eval(TemplateContext c)
        {
            var leftValue = _left.Eval(c);
            switch (_operator)
            {
                case ScriptBinaryOperator.And:
                {
                    var leftBool = c.ToBool(_leftSpan, leftValue);
                    if (!leftBool) return BoxFalse;
                    var rightValue = _right.Eval(c);
                    return c.ToBool(_rightSpan, rightValue) ? BoxTrue : BoxFalse;
                }
                case ScriptBinaryOperator.Or:
                {
                    var leftBool = c.ToBool(_leftSpan, leftValue);
                    if (leftBool) return BoxTrue;
                    var rightValue = _right.Eval(c);
                    return c.ToBool(_rightSpan, rightValue) ? BoxTrue : BoxFalse;
                }
                default:
                {
                    var rightValue = _right.Eval(c);
                    if (TryNumeric(_operator, leftValue, rightValue, out var fast))
                    {
                        return fast;
                    }
                    return ScriptBinaryExpression.Evaluate(c, _span, _operator, _leftSpan, leftValue, _rightSpan, rightValue);
                }
            }
        }

        /// <summary>
        /// The most common arithmetic and comparisons between ints and doubles, with the results of the general code.
        /// </summary>
        private static bool TryNumeric(ScriptBinaryOperator op, object? left, object? right, out object? result)
        {
            if (left is int li)
            {
                if (right is int ri)
                {
                    switch (op)
                    {
                        case ScriptBinaryOperator.Add: result = Fit((long)li + ri); return true;
                        case ScriptBinaryOperator.Subtract: result = Fit((long)li - ri); return true;
                        case ScriptBinaryOperator.Multiply: result = Fit((long)li * ri); return true;
                        case ScriptBinaryOperator.CompareEqual: result = li == ri ? BoxTrue : BoxFalse; return true;
                        case ScriptBinaryOperator.CompareNotEqual: result = li != ri ? BoxTrue : BoxFalse; return true;
                        case ScriptBinaryOperator.CompareLess: result = li < ri ? BoxTrue : BoxFalse; return true;
                        case ScriptBinaryOperator.CompareGreater: result = li > ri ? BoxTrue : BoxFalse; return true;
                        case ScriptBinaryOperator.CompareLessOrEqual: result = li <= ri ? BoxTrue : BoxFalse; return true;
                        case ScriptBinaryOperator.CompareGreaterOrEqual: result = li >= ri ? BoxTrue : BoxFalse; return true;
                    }
                }
                else if (right is double rd)
                {
                    return TryDouble(op, li, rd, out result);
                }
            }
            else if (left is double ld)
            {
                if (right is double rd)
                {
                    return TryDouble(op, ld, rd, out result);
                }
                if (right is int ri)
                {
                    return TryDouble(op, ld, ri, out result);
                }
            }

            result = null;
            return false;
        }

        private static object Fit(long value)
        {
            if (value >= int.MinValue && value <= int.MaxValue) return (int)value;
            return value;
        }

        private static bool TryDouble(ScriptBinaryOperator op, double left, double right, out object? result)
        {
            switch (op)
            {
                case ScriptBinaryOperator.Add: result = left + right; return true;
                case ScriptBinaryOperator.Subtract: result = left - right; return true;
                case ScriptBinaryOperator.Multiply: result = left * right; return true;
                case ScriptBinaryOperator.Divide: result = left / right; return true;
                case ScriptBinaryOperator.CompareEqual: result = left == right ? BoxTrue : BoxFalse; return true;
                case ScriptBinaryOperator.CompareNotEqual: result = left != right ? BoxTrue : BoxFalse; return true;
                case ScriptBinaryOperator.CompareLess: result = left < right ? BoxTrue : BoxFalse; return true;
                case ScriptBinaryOperator.CompareGreater: result = left > right ? BoxTrue : BoxFalse; return true;
                case ScriptBinaryOperator.CompareLessOrEqual: result = left <= right ? BoxTrue : BoxFalse; return true;
                case ScriptBinaryOperator.CompareGreaterOrEqual: result = left >= right ? BoxTrue : BoxFalse; return true;
            }
            result = null;
            return false;
        }

        private static readonly object BoxTrue = true;
        private static readonly object BoxFalse = false;
    }

    internal sealed class AssignNode : PlanNode
    {
        private readonly ScriptVariable _target;
        private readonly PlanNode _value;

        public AssignNode(ScriptAssignExpression node, ScriptVariable target, PlanNode value) : base(node)
        {
            _target = target;
            _value = value;
        }

        public override object? Eval(TemplateContext c)
        {
            var value = _value.Eval(c);
            c.SetValue(_target, value);
            return null;
        }
    }

    /// <summary>
    /// A function call. Simple calls to functions implemented in .NET are executed directly, others (including
    /// functions declared in a template, named arguments...) go through <see cref="ScriptFunctionCall.Call(TemplateContext, ScriptNode?, object?, bool, IReadOnlyList{ScriptExpression}?)"/>.
    /// </summary>
    internal sealed class CallNode : PlanNode
    {
        private readonly ScriptFunctionCall _call;
        private readonly PlanNode _target;
        private readonly PlanNode[]? _arguments; // null when the call can't use the direct path
        private readonly IReadOnlyList<ScriptExpression> _argumentExpressions;

        public CallNode(ScriptFunctionCall node, PlanNode target, PlanNode[]? arguments) : base(node)
        {
            _call = node;
            _target = target;
            _arguments = arguments;
            _argumentExpressions = node.Arguments;
        }

        public override object? Eval(TemplateContext c)
        {
            var function = _target.EvalAlias(c);
            if (function is null)
            {
                if (c.EnableRelaxedFunctionAccess)
                {
                    return null;
                }
                throw new ScriptRuntimeException(_call.Target!.Span, $"The function `{_call.Target}` was not found");
            }

            var arguments = _arguments;
            if (arguments is not null && function is DynamicCustomFunction dynamicFunction && CanInvokeDirectly(c, dynamicFunction, arguments.Length))
            {
                return Invoke(c, _call, dynamicFunction, _argumentExpressions, false, null, arguments);
            }

            c.CurrentNode = _call;
            return ScriptFunctionCall.Call(c, _call, function, false, _call.Arguments);
        }

        internal static bool CanInvokeDirectly(TemplateContext c, DynamicCustomFunction function, int argumentCount)
        {
            return c.BlockDelegates.Count == 0
                   && function.CanBeInvokedDirectly
                   && argumentCount >= function.RequiredParameterCount
                   && argumentCount <= function.ParameterCount
                   && !c.ErrorForStatementFunctionAsExpression;
        }

        /// <summary>
        /// Calls a function with positional arguments. <paramref name="argumentExpressions"/> must be the expressions
        /// of the arguments (the piped one first when there is one) for error reporting.
        /// </summary>
        internal static object? Invoke(TemplateContext c, ScriptNode caller, DynamicCustomFunction function, IReadOnlyList<ScriptExpression>? argumentExpressions, bool hasPipedValue, object? pipedValue, PlanNode[] arguments)
        {
            if (function is DelegateCustomFunction delegateFunction && delegateFunction.CanInvokeDirect)
            {
                return InvokeDelegate(c, caller, delegateFunction, argumentExpressions, hasPipedValue, pipedValue, arguments);
            }

            var values = c.RentArguments();
            try
            {
                // Like the interpreter, each argument is converted to its parameter type right after its evaluation,
                // reporting conversion errors at the location of the argument
                var expressionCount = argumentExpressions?.Count ?? 0;
                var parameterTotal = function.ParameterCount;
                var position = 0;
                if (hasPipedValue)
                {
                    values.Add(ConvertArgument(c, function, argumentExpressions, expressionCount, parameterTotal, 0, pipedValue));
                    position = 1;
                }

                for (int i = 0; i < arguments.Length; i++, position++)
                {
                    values.Add(ConvertArgument(c, function, argumentExpressions, expressionCount, parameterTotal, position, arguments[i].Eval(c)));
                }

                var parameterCount = function.ParameterCount;
                for (int i = values.Count; i < parameterCount; i++)
                {
                    var parameterInfo = function.GetParameterInfo(i);
                    values.Add(parameterInfo.HasDefaultValue ? parameterInfo.DefaultValue : null);
                }

                object? result;
                c.CurrentNode = caller;
                c.EnterFunction(caller);
                try
                {
                    result = function.Invoke(c, caller, values, null);
                }
                catch (ArgumentException ex)
                {
                    // Slow path to detect the argument index from the name if we can
                    var index = ScriptFunctionCall.GetParameterIndexByName(function, ex.ParamName);
                    if (index >= 0 && argumentExpressions is not null && index < argumentExpressions.Count)
                    {
                        throw new ScriptRuntimeException(argumentExpressions[index].Span, ex.Message);
                    }

                    throw;
                }
                catch (ScriptArgumentException ex)
                {
                    var index = ex.ArgumentIndex;
                    if (index >= 0 && argumentExpressions is not null && index < argumentExpressions.Count)
                    {
                        throw new ScriptRuntimeException(argumentExpressions[index].Span, ex.Message);
                    }

                    throw;
                }
                finally
                {
                    c.ExitFunction(caller);
                }

                c.FlowState = ScriptFlowState.None;
                return result;
            }
            finally
            {
                c.ReturnArguments(values);
            }
        }

        private static object? ConvertArgument(TemplateContext c, DynamicCustomFunction function, IReadOnlyList<ScriptExpression>? expressions, int expressionCount, int parameterCount, int position, object? value)
        {
            if (position >= parameterCount)
            {
                return value;
            }

            var span = position < expressionCount ? expressions![position].Span : c.CurrentSpan;
            return c.ToObject(span, value, function.GetParameterInfo(position).ParameterType);
        }

        /// <summary>
        /// Same as <see cref="Invoke"/> for reflected/delegate functions: arguments are evaluated and converted in place
        /// in a pooled array, without an intermediate <see cref="ScriptArray"/>.
        /// </summary>
        private static object? InvokeDelegate(TemplateContext c, ScriptNode caller, DelegateCustomFunction function, IReadOnlyList<ScriptExpression>? argumentExpressions, bool hasPipedValue, object? pipedValue, PlanNode[] arguments)
        {
            var reflectArgs = function.PrepareDirect(c, argumentExpressions, hasPipedValue, pipedValue, arguments);
            try
            {
                object? result;
                c.CurrentNode = caller;
                c.EnterFunction(caller);
                try
                {
                    result = function.InvokePrepared(c, caller, reflectArgs, (hasPipedValue ? 1 : 0) + arguments.Length);
                }
                catch (ArgumentException ex)
                {
                    var index = ScriptFunctionCall.GetParameterIndexByName(function, ex.ParamName);
                    if (index >= 0 && argumentExpressions is not null && index < argumentExpressions.Count)
                    {
                        throw new ScriptRuntimeException(argumentExpressions[index].Span, ex.Message);
                    }

                    throw;
                }
                catch (ScriptArgumentException ex)
                {
                    var index = ex.ArgumentIndex;
                    if (index >= 0 && argumentExpressions is not null && index < argumentExpressions.Count)
                    {
                        throw new ScriptRuntimeException(argumentExpressions[index].Span, ex.Message);
                    }

                    throw;
                }
                finally
                {
                    c.ExitFunction(caller);
                }

                c.FlowState = ScriptFlowState.None;
                return result;
            }
            finally
            {
                c.ReleaseReflectionArguments(reflectArgs);
            }
        }
    }

    /// <summary>A pipe whose destination is a function (called or not) that can be invoked directly.</summary>
    internal sealed class PipeNode : PlanNode
    {
        private readonly ScriptPipeCall _pipe;
        private readonly PlanNode _from;
        private readonly PlanNode _destinationTarget; // the function expression
        private readonly ScriptFunctionCall? _destinationCall;
        private readonly PlanNode[] _arguments;
        private readonly IReadOnlyList<ScriptExpression> _argumentExpressions;
        private readonly SourceSpan _toSpan;

        public PipeNode(ScriptPipeCall node, PlanNode from, PlanNode destinationTarget, ScriptFunctionCall? destinationCall, PlanNode[] arguments) : base(node)
        {
            _pipe = node;
            _from = from;
            _destinationTarget = destinationTarget;
            _destinationCall = destinationCall;
            _arguments = arguments;
            _toSpan = node.To!.Span;

            var expressions = new List<ScriptExpression>(1 + arguments.Length) { node.From! };
            if (destinationCall is not null)
            {
                expressions.AddRange(destinationCall.Arguments);
            }
            _argumentExpressions = expressions;
        }

        public override object? Eval(TemplateContext c)
        {
            var function = _destinationTarget.EvalAlias(c);
            if (function is DynamicCustomFunction dynamicFunction && CallNode.CanInvokeDirectly(c, dynamicFunction, 1 + _arguments.Length))
            {
                var piped = _from.Eval(c);
                return CallNode.Invoke(c, (ScriptNode?)_destinationCall ?? _pipe.To!, dynamicFunction, _argumentExpressions, true, piped, _arguments);
            }

            // Everything else (including errors) is handled by the interpreter
            return c.Evaluate(_pipe);
        }
    }

    internal sealed class RawTextNode : PlanNode
    {
        private readonly string? _text;
        private readonly int _index;
        private readonly int _length;

        public RawTextNode(ScriptRawStatement node) : base(node)
        {
            var slice = node.Text;
            if (slice.Length > 0 && !string.IsNullOrEmpty(slice.FullText))
            {
                _text = slice.FullText;
                _index = slice.Index;
                _length = slice.Length;
            }
        }

        public override object? Eval(TemplateContext c)
        {
            if (_text is null)
            {
                return null;
            }

            if (c.EnableOutput)
            {
                c.WriteText(_text, _index, _length);
                return null;
            }

            return _text.Substring(_index, _length);
        }
    }

    internal sealed class ExpressionStatementNode : PlanNode
    {
        private readonly PlanNode? _expression;
        private Type? _lastPlainType;

        public ExpressionStatementNode(ScriptExpressionStatement node, PlanNode? expression) : base(node)
        {
            _expression = expression;
        }

        public override object? Eval(TemplateContext c)
        {
            if (_expression is null)
            {
                return null;
            }

            var result = _expression.Eval(c);
            if (result is not null)
            {
                // This code is necessary for wrap to work
                var type = result.GetType();
                if (!ReferenceEquals(type, _lastPlainType))
                {
                    if (result is ScriptNode codeDelegate)
                    {
                        return c.Evaluate(codeDelegate);
                    }
                    _lastPlainType = type;
                }
            }
            return result;
        }
    }

    internal sealed class IfNode : PlanNode
    {
        private readonly PlanNode? _condition;
        private readonly SourceSpan _conditionSpan;
        private readonly PlanNode? _then;
        private readonly PlanNode? _else;

        public IfNode(ScriptIfStatement node, PlanNode? condition, PlanNode? then, PlanNode? @else) : base(node)
        {
            _condition = condition;
            _conditionSpan = node.Condition?.Span ?? default;
            _then = then;
            _else = @else;
        }

        public override object? Eval(TemplateContext c)
        {
            if (_condition is null)
            {
                return null;
            }

            var condition = c.ToBool(_conditionSpan, _condition.Eval(c));
            var branch = condition ? _then : _else;
            if (branch is null)
            {
                return null;
            }

            c.CurrentNode = branch.Node;
            return branch.Eval(c);
        }
    }

    internal sealed class ElseNode : PlanNode
    {
        private readonly PlanNode? _body;

        public ElseNode(ScriptElseStatement node, PlanNode? body) : base(node)
        {
            _body = body;
        }

        public override object? Eval(TemplateContext c)
        {
            if (_body is null)
            {
                return null;
            }

            c.CurrentNode = _body.Node;
            return _body.Eval(c);
        }
    }

    internal sealed class BlockNode : PlanNode
    {
        private readonly ScriptStatement[] _statements;
        private readonly ScriptEscapeStatement?[] _escapes; // non null for escape statements
        private readonly PlanNode?[] _nodes; // null for statements that are skipped
        private readonly bool[] _canOutput;
        private readonly SourceSpan _span;

        public BlockNode(ScriptBlockStatement node, PlanNode?[] nodes) : base(node)
        {
            _statements = new ScriptStatement[node.Statements.Count];
            _escapes = new ScriptEscapeStatement?[_statements.Length];
            _canOutput = new bool[_statements.Length];
            for (int i = 0; i < _statements.Length; i++)
            {
                _statements[i] = node.Statements[i];
                _escapes[i] = _statements[i] as ScriptEscapeStatement;
                _canOutput[i] = _statements[i].CanOutput;
            }
            _nodes = nodes;
            _span = node.Span;
        }

        public override object? Eval(TemplateContext c)
        {
            var autoIndent = c.AutoIndent;
            object? result = null;
            var statements = _statements;
            var nodes = _nodes;
            string? previousIndent = c.CurrentIndent;
            string? currentIndent = previousIndent;
            try
            {
                for (int i = 0; i < statements.Length; i++)
                {
                    // Throws a cancellation
                    c.CheckCancellation();

                    var node = nodes[i];
                    if (node is null)
                    {
                        // Skipped statement, the only one that matters is an escape that changes the indentation
                        var escape = _escapes[i];
                        if (autoIndent && escape is not null)
                        {
                            if (escape.IsEntering)
                            {
                                currentIndent = escape.Indent;
                            }
                            else if (escape.IsClosing)
                            {
                                currentIndent = previousIndent;
                            }
                        }
                        c.CurrentIndent = currentIndent;
                        continue;
                    }

                    c.CurrentIndent = currentIndent;

                    var statement = statements[i];
                    c.CurrentNode = statement;
                    result = node.Eval(c);

                    // Top-level assignment expression don't output anything
                    if (!_canOutput[i])
                    {
                        result = null;
                    }
                    else if (result is not null && c.FlowState != ScriptFlowState.Return && c.EnableOutput)
                    {
                        c.WriteValue(_span, result);
                        result = null;
                    }

                    // If flow state is different, we need to exit this loop
                    if (c.FlowState != ScriptFlowState.None)
                    {
                        break;
                    }
                }
            }
            finally
            {
                c.CurrentIndent = previousIndent;
            }

            return result;
        }
    }

    /// <summary>The root of a plan: a page.</summary>
    internal sealed class PageNode : PlanNode
    {
        private readonly PlanNode? _body;

        public PageNode(ScriptPage node, PlanNode? body) : base(node)
        {
            _body = body;
        }

        public override object? Eval(TemplateContext c)
        {
            c.FlowState = ScriptFlowState.None;
            try
            {
                System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
                if (_body is null)
                {
                    return null;
                }
                c.CurrentNode = _body.Node;
                return _body.Eval(c);
            }
            finally
            {
                c.FlowState = ScriptFlowState.None;
            }
        }
    }
}
