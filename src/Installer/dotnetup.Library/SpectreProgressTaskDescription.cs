// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Spectre.Console;

namespace Microsoft.DotNet.Tools.Bootstrapper;

internal sealed class SpectreProgressTaskDescription(string description)
{
    private string? _displayDescription;
    private string? _detail;
    private bool _isMarkup;

    public string Description { get; private set; } = description;

    public void Report(string? detail) => _detail = detail;

    public void Complete(string description, string? detail)
    {
        Description = description;
        _detail = detail;
    }

    public void SetDisplayDescription(string? description, string? detail, bool isMarkup)
    {
        _displayDescription = description;
        _isMarkup = description is not null && isMarkup;
        _detail = detail;
    }

    public string Render(int width)
    {
        string label = _displayDescription ?? Description;
        if (!_isMarkup)
        {
            label = label.EscapeMarkup();
        }
        string padded = label + new string(' ', Math.Max(0, width - Description.Length));
        return string.IsNullOrEmpty(_detail)
            ? padded
            : $"{padded} {_detail.EscapeMarkup()}";
    }
}
