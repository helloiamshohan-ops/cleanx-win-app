// The Windows Desktop SDK's implicit using set omits System.IO, which the shell needs for
// path handling. Declare it once here instead of repeating it in every file.
global using System.IO;
