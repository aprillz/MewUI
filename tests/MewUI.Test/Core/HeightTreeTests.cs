using Aprillz.MewUI;

namespace MewUI.Test.Core;

[TestClass]
public sealed class HeightTreeTests
{
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void RandomEdits_AnswerAsAPlainListDoes(int seed)
    {
        var random = new Random(seed);
        var tree = new HeightTree();
        var list = new List<double>();
        var widths = new List<double>();
        for (int step = 0; step < 4000; step++)
        {
            int index = random.Next(list.Count + 1);
            switch (random.Next(list.Count == 0 ? 1 : 5))
            {
                case 0:
                    int added = random.Next(1, 30);
                    double addedHeight = random.Next(3) * 20;
                    double addedWidth = random.Next(3) * 10;
                    tree.Insert(index, added, addedHeight, addedWidth);
                    list.InsertRange(index, Enumerable.Repeat(addedHeight, added));
                    widths.InsertRange(index, Enumerable.Repeat(addedWidth, added));
                    break;
                case 1:
                    int removed = Math.Min(random.Next(1, 25), list.Count - index);
                    tree.Remove(index, removed);
                    list.RemoveRange(index, removed);
                    widths.RemoveRange(index, removed);
                    break;
                default:
                    index = Math.Min(index, list.Count - 1);
                    double height = random.Next(4) * 20;
                    double width = random.Next(100);
                    tree.Set(index, height, width);
                    list[index] = height;
                    widths[index] = width;
                    break;
            }

            double estimate = random.Next(1, 60);
            double Height(double height) => height > 0 ? height : estimate;
            Assert.AreEqual(list.Count, tree.Count);
            Assert.AreEqual(list.Count(height => height > 0), tree.MeasuredCount);
            Assert.AreEqual(list.Sum(), tree.MeasuredSum);
            Assert.AreEqual(widths.DefaultIfEmpty(0).Max(), tree.MaxWidth);
            Assert.AreEqual(list.Sum(Height), tree.GetTotal(estimate));
            if (list.Count == 0)
            {
                continue;
            }

            int probe = random.Next(list.Count);
            double top = list.Take(probe).Sum(Height);
            Assert.AreEqual(list[probe], tree.GetHeight(probe));
            Assert.AreEqual(top, tree.GetTop(probe, estimate));
            Assert.AreEqual(probe, tree.FindIndex(top, estimate));
            Assert.AreEqual(probe, tree.FindIndex(top + Height(list[probe]) - 0.5, estimate));
            Assert.AreEqual(list.Count, tree.FindIndex(double.MaxValue, estimate));
        }
    }
}
