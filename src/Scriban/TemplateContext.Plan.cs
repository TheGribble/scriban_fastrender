// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#nullable enable

using System;
using System.Runtime.CompilerServices;
using Scriban.Helpers;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Runtime.Plan;
using Scriban.Syntax;

namespace Scriban
{
#if SCRIBAN_PUBLIC
    public
#else
    internal
#endif
    partial class TemplateContext
    {
        private FastStack<ScriptArray> _availableArgumentArrays = new FastStack<ScriptArray>(4);

        /// <summary>
        /// Gets or sets a value indicating whether parsed templates may be evaluated through their optimized
        /// execution plan. The plan produces exactly the same results as the syntax tree interpreter, it is
        /// only faster. Switch this off to force the interpreter (for diagnostics). Default is <c>true</c>.
        /// </summary>
        /// <remarks>
        /// The plan is used only for plain <see cref="TemplateContext"/> instances (not derived classes)
        /// that don't use <see cref="TryGetVariable"/>, <see cref="TryGetMember"/>, <see cref="RenderRuntimeException"/>
        /// or scientific mode. Other contexts transparently use the interpreter.
        /// </remarks>
        public bool EnablePlanEvaluation { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether member getters and reflected function calls may be turned into
        /// compiled delegates (via <c>System.Linq.Expressions</c>) for speed. Default is <c>true</c> when the runtime
        /// can JIT-compile code, and <c>false</c> on AOT-only runtimes (for example IL2CPP), where compiling
        /// expressions is interpreted and slower than plain reflection. When <c>false</c>, plain reflection is used.
        /// </summary>
        /// <remarks>Set this once at startup, before any template is rendered.</remarks>
        public static bool UseCompiledDelegates { get; set; } = DetectDynamicCode();

        private static bool DetectDynamicCode()
        {
            try
            {
                var feature = Type.GetType("System.Runtime.CompilerServices.RuntimeFeature");
                var property = feature?.GetProperty("IsDynamicCodeCompiled");
                return property?.GetValue(null) is not bool compiled || compiled;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// Incremented whenever the cached member accessors are discarded, to invalidate the inline caches of plans.
        /// </summary>
        internal int AccessorEpoch;

        /// <summary>
        /// True while a template plan is running on this context.
        /// </summary>
        internal bool PlanActive;

        internal bool CanUsePlan
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => EnablePlanEvaluation
                   && GetType() == typeof(TemplateContext)
                   && TryGetVariable is null
                   && TryGetMember is null
                   && RenderRuntimeException is null
                   && !UseScientific
                   && _currentPipeArguments is null;
        }

        internal object? RunPlan(ScriptNode page, PlanNode root)
        {
            var previousFunctionCallState = _isFunctionCallDisabled;
            var previousLevel = _getOrSetValueLevel;
            var previousNode = CurrentNode;
            var previousActive = PlanActive;
            try
            {
                CurrentNode = page;
                _getOrSetValueLevel = 0;
                _isFunctionCallDisabled = false;
                PlanActive = true;
                return root.Eval(this);
            }
            catch (Exception ex) when (!(ex is ScriptRuntimeException))
            {
                throw new ScriptRuntimeException(CurrentNode?.Span ?? page.Span, ex.Message, ex);
            }
            finally
            {
                PlanActive = previousActive;
                CurrentNode = previousNode;
                _getOrSetValueLevel = previousLevel;
                _isFunctionCallDisabled = previousFunctionCallState;
            }
        }

        /// <summary>
        /// Calls a function that was found where a value was expected (e.g `{{ date.now }}`), as the interpreter does.
        /// </summary>
        internal object? PlanAutoCall(ScriptNode node, object? value)
        {
            CurrentNode = node;
            return ScriptFunctionCall.Call(this, node, value, false, null);
        }

        /// <summary>
        /// Same as <see cref="Write(SourceSpan, object?)"/> with a shortcut for strings.
        /// </summary>
        internal void WriteValue(SourceSpan span, object value)
        {
            if (_objectToStringLevel == 0)
            {
                var limit = LimitToString;
                if (value is string text)
                {
                    if (limit <= 0 || text.Length < limit)
                    {
                        WriteText(text, 0, text.Length);
                        return;
                    }
                }
                else if (limit <= 0 || limit >= 64)
                {
                    // Same text as ObjectToString (that formats with this context as the provider) without its bookkeeping
                    switch (Type.GetTypeCode(value.GetType()))
                    {
                        case TypeCode.Int32:
                            WriteText(((int)value).ToString(CurrentCulture));
                            return;
                        case TypeCode.Boolean:
                            WriteText((bool)value ? "true" : "false");
                            return;
                        case TypeCode.Int64:
                            WriteText(((long)value).ToString(CurrentCulture));
                            return;
                        case TypeCode.Double:
                            WriteText(((double)value).ToString(CurrentCulture));
                            return;
                    }
                }
            }
            Write(span, value);
        }

        internal void WriteText(string text)
        {
            WriteText(text, 0, text.Length);
        }

        /// <summary>
        /// Same as <see cref="Write(string?, int, int)"/> with a shortcut when nothing special (indentation, limit) is going on.
        /// </summary>
        internal void WriteText(string text, int index, int count)
        {
            var indent = CurrentIndent;
            if ((indent is null || (indent.Length == 0 && IndentOnEmptyLines)) && _output is StringBuilderOutput builderOutput)
            {
                var limit = OutputLimit ?? LimitToString;
                if (limit <= 0)
                {
                    if (count > 0)
                    {
                        _previousTextWasNewLine = text[index + count - 1] == '\n';
                    }
                    builderOutput.Builder.Append(text, index, count);
                    return;
                }

                if (count > 0 && count <= limit - _currentOutputLength)
                {
                    _previousTextWasNewLine = text[index + count - 1] == '\n';
                    builderOutput.Builder.Append(text, index, count);
                    _currentOutputLength += count;
                    return;
                }
            }

            Write(text, index, count);
        }

        /// <summary>
        /// Same as <see cref="GetValue(ScriptVariable)"/> with a shortcut for the usual case of a global variable
        /// found directly in a plain <see cref="ScriptObject"/>.
        /// </summary>
        internal object? GetValueFast(ScriptVariable variable)
        {
            if (variable.Scope == ScriptVariableScope.Global && _functionContexts.Count == 0)
            {
                var items = _globalContexts.Items;
                for (int i = _globalContexts.Count - 1; i >= 0; i--)
                {
                    var context = items[i];
                    var loopCount = context.Loops.Count;
                    if (loopCount != 0)
                    {
                        var loops = context.Loops.Items;
                        for (int j = loopCount - 1; j >= 0; j--)
                        {
                            var loop = loops[j];
                            if (loop.GetType() != typeof(ScriptObject))
                            {
                                return GetValue(variable);
                            }

                            if (loop.Store.TryGetValue(variable.Name, out var loopValue))
                            {
                                return loopValue.Value;
                            }
                        }
                    }

                    var localObject = context.LocalObject;
                    if (localObject is null)
                    {
                        continue;
                    }

                    if (localObject.GetType() == typeof(ScriptObject))
                    {
                        if (((ScriptObject)localObject).Store.TryGetValue(variable.Name, out var internalValue))
                        {
                            return internalValue.Value;
                        }
                    }
                    else if (localObject.TryGetValue(this, variable.Span, variable.Name, out var value))
                    {
                        return value;
                    }

                    if (i == 0)
                    {
                        // Not found anywhere: let the regular code handle strict variables
                        break;
                    }
                }
            }

            return GetValue(variable);
        }

        /// <summary>
        /// Throws if the cancellation token was triggered (<see cref="CheckAbort"/> without the stack check).
        /// </summary>
        internal void CheckCancellation()
        {
            var token = CancellationToken;
            if (token.IsCancellationRequested)
            {
                throw new ScriptAbortException(CurrentNode?.Span ?? new SourceSpan(), token);
            }
        }

        /// <summary>
        /// Same as <see cref="SetLoopVariable"/> for a plain context: one lookup for the usual case.
        /// </summary>
        internal void SetLoopVariableFast(ScriptVariable variable, object? value)
        {
            var context = variable.Scope == ScriptVariableScope.Global
                ? GetCurrentGlobalVariableContext()
                : _currentLocalContext;
            if (context is not null && context.Loops.Count > 0)
            {
                var store = context.Loops.Peek();
                if (store.GetType() == typeof(ScriptObject) && !store.IsReadOnly)
                {
                    var name = variable.Name;
#if NET6_0_OR_GREATER
                    ref var slot = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(store.Store, name, out var exists);
                    if (!exists || !slot.IsReadOnly)
                    {
                        slot = new ScriptObject.InternalValue(value, false);
                        return;
                    }
#else
                    if (!store.Store.TryGetValue(name, out var existing) || !existing.IsReadOnly)
                    {
                        store.Store[name] = new ScriptObject.InternalValue(value, false);
                        return;
                    }
#endif
                }
            }

            SetLoopVariable(variable, value);
        }

        internal ScriptArray RentArguments()
        {
            return _availableArgumentArrays.Count > 0 ? _availableArgumentArrays.Pop() : new ScriptArray(4);
        }

        internal void ReturnArguments(ScriptArray array)
        {
            array.Clear();
            _availableArgumentArrays.Push(array);
        }
    }
}
