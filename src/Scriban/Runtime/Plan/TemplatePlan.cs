// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#nullable enable

using System.Collections.Generic;
using Scriban.Syntax;

namespace Scriban.Runtime.Plan
{
    /// <summary>
    /// Builds an execution plan (a tree of <see cref="PlanNode"/>) from a parsed template.
    /// </summary>
    internal static class TemplatePlan
    {
        public static PlanNode Compile(ScriptPage page)
        {
            return new PageNode(page, page.Body is null ? null : CompileBlock(page.Body));
        }

        private static PlanNode CompileBlock(ScriptBlockStatement block)
        {
            var statements = block.Statements;
            var nodes = new PlanNode?[statements.Count];
            for (int i = 0; i < nodes.Length; i++)
            {
                var statement = statements[i];
                nodes[i] = statement.CanSkipEvaluation ? null : Compile(statement);
            }
            return new BlockNode(block, nodes);
        }

        private static PlanNode? CompileOptional(ScriptNode? node)
        {
            return node is null ? null : Compile(node);
        }

        private static PlanNode Compile(ScriptNode node)
        {
            // Exact types only: a derived class might override the behavior
            var type = node.GetType();

            if (type == typeof(ScriptBlockStatement))
            {
                return CompileBlock((ScriptBlockStatement)node);
            }

            if (type == typeof(ScriptRawStatement))
            {
                return new RawTextNode((ScriptRawStatement)node);
            }

            if (type == typeof(ScriptExpressionStatement))
            {
                var statement = (ScriptExpressionStatement)node;
                return new ExpressionStatementNode(statement, CompileOptional(statement.Expression));
            }

            if (type == typeof(ScriptIfStatement))
            {
                var statement = (ScriptIfStatement)node;
                return new IfNode(statement, CompileOptional(statement.Condition), CompileOptional(statement.Then), CompileOptional(statement.Else));
            }

            if (type == typeof(ScriptElseStatement))
            {
                var statement = (ScriptElseStatement)node;
                return new ElseNode(statement, CompileOptional(statement.Body));
            }

            if (type == typeof(ScriptLiteral))
            {
                return new LiteralNode((ScriptLiteral)node);
            }

            if (type == typeof(ScriptVariableGlobal) || type == typeof(ScriptVariableLocal))
            {
                return new VariableNode((ScriptVariable)node);
            }

            if (type == typeof(ScriptNestedExpression))
            {
                var nested = (ScriptNestedExpression)node;
                if (nested.Expression is not null)
                {
                    return new NestedNode(nested, Compile(nested.Expression));
                }
            }
            else if (type == typeof(ScriptMemberExpression))
            {
                var member = (ScriptMemberExpression)node;
                if (member.Target is not null && member.Member is not null)
                {
                    return new MemberNode(member, Compile(member.Target));
                }
            }
            else if (type == typeof(ScriptConditionalExpression))
            {
                var conditional = (ScriptConditionalExpression)node;
                if (conditional.Condition is not null && conditional.ThenValue is not null && conditional.ElseValue is not null)
                {
                    return new ConditionalNode(conditional, Compile(conditional.Condition), Compile(conditional.ThenValue), Compile(conditional.ElseValue));
                }
            }
            else if (type == typeof(ScriptUnaryExpression))
            {
                var unary = (ScriptUnaryExpression)node;
                if (unary.Right is not null && unary.Operator != ScriptUnaryOperator.FunctionAlias)
                {
                    return new UnaryNode(unary, Compile(unary.Right));
                }
            }
            else if (type == typeof(ScriptBinaryExpression))
            {
                var binary = (ScriptBinaryExpression)node;
                if (binary.Left is not null && binary.Right is not null)
                {
                    return new BinaryNode(binary, Compile(binary.Left), Compile(binary.Right));
                }
            }
            else if (type == typeof(ScriptAssignExpression))
            {
                var assign = (ScriptAssignExpression)node;
                if (assign.Target is ScriptVariable variable && assign.Value is not null && assign.EqualToken.TokenType == Parsing.TokenType.Equal
                    && (variable.GetType() == typeof(ScriptVariableGlobal) || variable.GetType() == typeof(ScriptVariableLocal)))
                {
                    return new AssignNode(assign, variable, Compile(assign.Value));
                }
            }
            else if (type == typeof(ScriptFunctionCall))
            {
                var call = (ScriptFunctionCall)node;
                if (IsFunctionReference(call.Target))
                {
                    return new CallNode(call, Compile(call.Target!), TryCompileArguments(call.Arguments));
                }
            }
            else if (type == typeof(ScriptPipeCall))
            {
                var pipe = (ScriptPipeCall)node;
                var compiled = TryCompilePipe(pipe);
                if (compiled is not null)
                {
                    return compiled;
                }
            }
            else if (type == typeof(ScriptForStatement) || type == typeof(ScriptTableRowStatement))
            {
                // The loop machinery stays the same, only the body of the loop is run by the plan
                var loop = (ScriptForStatement)node;
                if (loop.Body is not null)
                {
                    loop.PlanBody = CompileBlock(loop.Body);
                }
                if (loop.Iterator is not null)
                {
                    loop.PlanIterator = Compile(loop.Iterator);
                }
            }
            else if (type == typeof(ScriptWhileStatement))
            {
                var loop = (ScriptWhileStatement)node;
                if (loop.Body is not null)
                {
                    loop.PlanBody = CompileBlock(loop.Body);
                }
                if (loop.Condition is not null)
                {
                    loop.PlanCondition = Compile(loop.Condition);
                }
            }

            return new InterpretedNode(node);
        }

        private static bool IsFunctionReference(ScriptExpression? target)
        {
            if (target is null)
            {
                return false;
            }
            var type = target.GetType();
            return type == typeof(ScriptVariableGlobal) || type == typeof(ScriptVariableLocal)
                   || (type == typeof(ScriptMemberExpression) && ((ScriptMemberExpression)target).Member is not null && ((ScriptMemberExpression)target).Target is not null);
        }

        /// <summary>Compiles positional arguments. Returns null if some arguments need the full interpreter handling.</summary>
        private static PlanNode[]? TryCompileArguments(IReadOnlyList<ScriptExpression> arguments)
        {
            var result = new PlanNode[arguments.Count];
            for (int i = 0; i < result.Length; i++)
            {
                var argument = arguments[i];
                if (argument is ScriptNamedArgument || (argument is ScriptUnaryExpression unary && unary.Operator == ScriptUnaryOperator.FunctionParametersExpand))
                {
                    return null;
                }
                result[i] = Compile(argument);
            }
            return result;
        }

        private static PlanNode? TryCompilePipe(ScriptPipeCall pipe)
        {
            if (pipe.From is null || pipe.To is null)
            {
                return null;
            }

            var to = pipe.To;
            ScriptFunctionCall? call = null;
            ScriptExpression functionReference;
            if (to.GetType() == typeof(ScriptFunctionCall))
            {
                call = (ScriptFunctionCall)to;
                if (call.Target is null)
                {
                    return null;
                }
                functionReference = call.Target;
            }
            else
            {
                functionReference = to;
            }

            if (!IsFunctionReference(functionReference))
            {
                return null;
            }

            PlanNode[] arguments;
            if (call is not null)
            {
                var compiled = TryCompileArguments(call.Arguments);
                if (compiled is null)
                {
                    return null;
                }
                arguments = compiled;
            }
            else
            {
                arguments = System.Array.Empty<PlanNode>();
            }

            return new PipeNode(pipe, Compile(pipe.From), Compile(functionReference), call, arguments);
        }
    }
}
