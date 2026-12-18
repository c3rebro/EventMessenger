#region Using directives
using System;
using System.Reflection;
using System.Resources;
using System.Runtime.InteropServices;

#endregion
// General Information about an assembly is controlled through the following 
// set of attributes. Change these attribute values to modify the information
// associated with an assembly.
[assembly: AssemblyTitle ("EventMessenger")]
[assembly: AssemblyDescription ("LSM.Online Event and TaskManagement")]
[assembly: AssemblyConfiguration ("")]
[assembly: AssemblyCompany ("Messgeraetetechnik Hansen")]
[assembly: AssemblyProduct ("")]
[assembly: AssemblyCopyright ("Copyright 2023")]
[assembly: AssemblyTrademark ("")]
[assembly: AssemblyCulture ("")]
// This sets the default COM visibility of types in the assembly to invisible.
// If you need to expose a type to COM, use [ComVisible(true)] on that type.
[assembly: ComVisible (false)]
// lets the characterization tests (tests/EventMessenger.Tests) reach the extracted internal seams
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("EventMessenger.Tests")]
// The assembly version has following format :
//
// Major.Minor.Build.Revision
//
// You can specify all the values or you can use the default the Revision and 
// Build Numbers by using the '*' as shown below:
[assembly: AssemblyVersion ("0.3.*")]
[assembly: Guid ("7448780e-b66a-43d3-be5a-eeba38a821ef")]
[assembly: CLSCompliant (false)]
