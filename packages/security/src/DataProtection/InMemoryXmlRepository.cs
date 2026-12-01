using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Cadence.Security.DataProtection;

/// <summary>
/// Process-local in-memory <see cref="IXmlRepository"/> used by offline test hosts (<c>StartupValidationFactory</c> and
/// <c>TestServer</c>) so Data Protection exercises the full <c>SetApplicationName</c> key-ring pipeline without reading
/// or writing any files on the host filesystem.
/// </summary>
public sealed class InMemoryXmlRepository : IXmlRepository
{
    private readonly Lock _gate = new();
    private readonly List<XElement> _elements = [];

    /// <inheritdoc />
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (_gate)
        {
            return _elements.Select(static element => new XElement(element)).ToArray();
        }
    }

    /// <inheritdoc />
    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);

        var copy = new XElement(element);
        lock (_gate)
        {
            _elements.Add(copy);
        }
    }
}
