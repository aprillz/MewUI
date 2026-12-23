using Aprillz.MewUI.Controls;

namespace MewUI.Test.Controls;

[TestClass]
public sealed class RowHeightTreeTests
{
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void RandomEdits_AnswerAsAPlainListDoes(int seed)
    {
        var random = new Random(seed);
        var tree = new RowHeightTree();
        var list = new List<double>();
        for (int step = 0; step < 4000; step++)
        {
            int index = random.Next(list.Count + 1);
            switch (random.Next(list.Count == 0 ? 1 : 5))
            {
                case 0:
                    int added = random.Next(1, 30);
                    tree.Insert(index, added);
                    list.InsertRange(index, Enumerable.Repeat(0d, added));
                    break;
                case 1:
                    int removed = Math.Min(random.Next(1, 25), list.Count - index);
                    tree.Remove(index, removed);
                    list.RemoveRange(index, removed);
                    break;
                default:
                    index = Math.Min(index, list.Count - 1);
                    double height = random.Next(4) * 20;
                    tree.SetHeight(index, height);
                    list[index] = height;
                    break;
            }

            double estimate = random.Next(1, 60);
            double Height(double height) => height > 0 ? height : estimate;
            Assert.AreEqual(list.Count, tree.Count);
            Assert.AreEqual(list.Count(height => height > 0), tree.MeasuredCount);
            Assert.AreEqual(list.Sum(), tree.MeasuredSum);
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
