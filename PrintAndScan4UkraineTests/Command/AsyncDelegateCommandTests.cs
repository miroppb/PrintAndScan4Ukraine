using PrintAndScan4Ukraine.Command;
using System;
using System.Threading.Tasks;

namespace PrintAndScan4UkraineTests.Command
{
    [TestClass]
    public class AsyncDelegateCommandTests
    {
        [TestMethod]
        public async Task ExecuteAsync_RoutesExceptionsToTheHook()
        {
            Exception? captured = null;
            var command = new AsyncDelegateCommand(
                () => throw new InvalidOperationException("boom"),
                onError: ex => captured = ex);

            await command.ExecuteAsync();

            Assert.IsInstanceOfType<InvalidOperationException>(captured);
            Assert.AreEqual("boom", captured!.Message);
            Assert.IsFalse(command.IsExecuting);
        }

        [TestMethod]
        public async Task CanExecute_IsFalseWhileTheHandlerRuns()
        {
            var gate = new TaskCompletionSource();
            var command = new AsyncDelegateCommand(() => gate.Task);

            var run = command.ExecuteAsync();

            Assert.IsFalse(command.CanExecute(null));

            gate.SetResult();
            await run;

            Assert.IsTrue(command.CanExecute(null));
        }
    }
}
