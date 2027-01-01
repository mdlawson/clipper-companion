using System.Text;
using Tombo.Cli;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
return new Commands(Console.Out, Console.Error, AppLauncher.Open).Run(args);
