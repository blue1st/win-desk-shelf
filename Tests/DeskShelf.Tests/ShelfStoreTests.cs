using Xunit;

namespace DeskShelf.Tests
{
    public class ShelfStoreTests
    {
        [Fact]
        public void InstanceInitializesWithoutLoadingOrReenteringConstructor()
        {
            var first = ShelfStore.Instance;
            var second = ShelfStore.Instance;

            Assert.Same(first, second);
            Assert.True(ShelfStore.HasInstance);
            Assert.Empty(first.Shelves);
        }
    }
}
