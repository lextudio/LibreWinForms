// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using Windows.Win32.System.Ole;

namespace System.Windows.Forms;

public partial class Control
{
    private class AxSourcingSite : ISite
    {
        private readonly AgileComPointer<IOleClientSite> _clientSite;
        private string? _name;

        internal AxSourcingSite(IComponent component, AgileComPointer<IOleClientSite> clientSite, string? name)
        {
            Component = component;
            _clientSite = clientSite;
            _name = name;
        }

        /// <summary>
        ///  The component sited by this component site.
        /// </summary>
        public IComponent Component { get; }

        /// <summary>
        ///  The container in which the component is sited.
        /// </summary>
        public IContainer? Container => null;

        // Once a control sited in the document of a browser could ask for that document here.
        public object? GetService(Type service)
        {
            return null;
        }

        /// <summary>
        ///  Indicates whether the component is in design mode.
        /// </summary>
        public bool DesignMode => false;

        /// <summary>
        ///  The name of the component.
        /// </summary>
        public string? Name
        {
            get => _name;

            [RequiresUnreferencedCode(TrimmingConstants.SiteNameMessage)]
            set
            {
                if (value is null || _name is null)
                {
                    _name = value;
                }
            }
        }
    }
}
