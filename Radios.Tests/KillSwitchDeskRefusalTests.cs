using System;
using System.Reflection;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1512: a kill switch test class that refuses an unsafe desk gives nothing
    /// away. Both took the settings scope before they looked, and a constructor that
    /// throws is never disposed, so one refusal failed every later test that needed
    /// the scope: thousands of failures for one cause.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class KillSwitchDeskRefusalTests
    {
        /// <summary>A speech backend that only has a name, and takes nothing.</summary>
        public class NamedBackend : DispatchProxy
        {
            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                if (method!.Name == "get_BackendName") return "a live reader";
                Type returns = method.ReturnType;
                return returns != typeof(void) && returns.IsValueType ? Activator.CreateInstance(returns) : null;
            }
        }

        [Theory]
        [InlineData(typeof(KillSwitchBlockedTraceTests))]
        [InlineData(typeof(KillSwitchWarningSpeechTests))]
        public void A_refusal_does_not_keep_the_settings_scope(Type testClass)
        {
            FieldInfo backend = Field("_backend"), initialized = Field("_initialized");
            object? backendWas = backend.GetValue(null), initializedWas = initialized.GetValue(null);
            try
            {
                backend.SetValue(null, DispatchProxy.Create<IScreenReader, NamedBackend>());
                initialized.SetValue(null, true);
                var refused = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(testClass));
                Assert.Contains("Refusing: the live speech backend is 'a live reader'",
                    refused.InnerException!.Message, StringComparison.Ordinal);
            }
            finally
            {
                backend.SetValue(null, backendWas);
                initialized.SetValue(null, initializedWas);
                OutputChannelRecorder.Configure(render: false, record: false);
            }

            // The next class that needs the scope still gets it.
            using var next = new RadioConfigStaticsScope(nameof(KillSwitchDeskRefusalTests));
        }

        private static FieldInfo Field(string name) =>
            typeof(ScreenReaderOutput).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!;
    }
}
