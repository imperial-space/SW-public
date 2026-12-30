using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Imperial.Medieval.Salary;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalAtmTest
{
    [Test]
    public async Task AllButtonsFitAfterBalanceUpdate()
    {
        await using var pair = await PoolManager.GetServerClient();
        var heights = new List<float>();
        await pair.Client.WaitAssertion(() =>
        {
            using var window = new MedievalAtmWindow();
            window.SetBalance(123456, 123, 123456);
            window.Measure(new Vector2(1024, 720));
            window.Arrange(UIBox2.FromDimensions(Vector2.Zero, window.DesiredSize));

            var buttons = FindButtons(window.Contents).ToArray();
            Assert.That(buttons, Has.Length.EqualTo(5));
            foreach (var button in buttons)
            {
                heights.Add(button.Height);
                button.Measure(new Vector2(button.Width, float.PositiveInfinity));
                Assert.That(button.Height, Is.Positive, button.Text);
                Assert.That(button.Height, Is.GreaterThanOrEqualTo(button.DesiredSize.Y), button.Text);
                Assert.That(button.GlobalPosition.Y + button.Height,
                    Is.LessThanOrEqualTo(window.Contents.GlobalPosition.Y + window.Contents.Height), button.Text);
            }
        });
        await pair.CleanReturnAsync();
        TestContext.Out.WriteLine($"ATM button heights: {string.Join(", ", heights)}");
    }

    private static IEnumerable<Button> FindButtons(Control parent)
    {
        foreach (var child in parent.Children)
        {
            if (child is Button button)
                yield return button;
            else
                foreach (var nested in FindButtons(child))
                    yield return nested;
        }
    }
}
