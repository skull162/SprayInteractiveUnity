using System.Runtime.CompilerServices;

// The native PS Move bindings stay internal to the runtime; the editor validator and tests inspect them.
[assembly: InternalsVisibleTo("Graffiti.Editor")]
[assembly: InternalsVisibleTo("Graffiti.Tests")]
