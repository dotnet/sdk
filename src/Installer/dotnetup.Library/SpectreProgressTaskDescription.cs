// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Spectre.Console;

namespace Microsoft.DotNet.Tools.Bootstrapper;

internal readonly record struct SpectreProgressTaskWidths(int Action, int Component, int Version, int Detail);

internal sealed class SpectreProgressTaskDescription
{
    private ProgressDescription? _fields;
    private string? _displayAction;
    private string? _detail;
    private bool _isMarkup;

    public SpectreProgressTaskDescription(string description)
    {
        Description = description;
    }

    public SpectreProgressTaskDescription(ProgressDescription description)
    {
        _fields = description;
        Description = description.ToString();
    }

    public string Description { get; private set; }

    public SpectreProgressTaskWidths Widths => _fields is null
        ? new(Description.Length, 0, 0, _detail?.Length ?? 0)
        : new(_fields.Action.Length, _fields.Component.Length, _fields.Version.Length, _detail?.Length ?? 0);

    public void Report(string? detail) => _detail = detail;

    public void Complete(string description, string? detail)
    {
        _fields = null;
        Description = description;
        _detail = detail;
    }

    public void Complete(ProgressDescription description, string? detail)
    {
        _fields = description;
        Description = description.ToString();
        _detail = detail;
    }

    public void SetDisplayAction(string? action, string? detail, bool isMarkup)
    {
        _displayAction = action;
        _isMarkup = action is not null && isMarkup;
        _detail = detail;
    }

    public string Render(SpectreProgressTaskWidths widths)
    {
        string label;
        if (_fields is null)
        {
            if (_displayAction is null)
            {
                label = Description.EscapeMarkup();
            }
            else
            {
                int spaceIndex = Description.IndexOf(' ', StringComparison.Ordinal);
                string rest = spaceIndex < 0 ? string.Empty : Description[spaceIndex..].EscapeMarkup();
                label = _displayAction + rest;
            }
            label += new string(' ', Math.Max(0, widths.Action - Description.Length));
        }
        else
        {
            string action = _displayAction ?? _fields.Action;
            if (!_isMarkup)
            {
                action = action.EscapeMarkup();
            }

            label = $"{action}{new string(' ', Math.Max(0, widths.Action - _fields.Action.Length))} " +
                $"{_fields.Component.EscapeMarkup().PadRight(widths.Component)} " +
                $"{_fields.Version.EscapeMarkup().PadRight(widths.Version)}";
        }

        return widths.Detail == 0
            ? label
            : $"{label} {(_detail ?? string.Empty).EscapeMarkup().PadRight(widths.Detail)}";
    }
}
