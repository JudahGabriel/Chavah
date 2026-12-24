using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using BitShuva.Chavah.Controllers;
using BitShuva.Chavah.Models;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

using Raven.Client.Documents.Session;

using Xunit;

namespace xUnitTests
{
    public class ArtistsControllerTests
    {
        [Fact]
        public async Task RecordDonation_AppendsAnUndistributedDonationAndPersistsIt()
        {
            var artist = new Artist { Id = "artists/1", Name = "Artist" };
            var existing = new Donation { Amount = 10 };
            artist.Donations.Add(existing);
            var session = CreateSession(artist);
            var controller = CreateController(session);
            var donation = ValidDonation();
            donation.DistributionDate = new DateTime(2026, 12, 24);

            var result = await controller.RecordDonation("artists/1", donation);

            Assert.IsType<OkResult>(result);
            Assert.Equal(2, artist.Donations.Count);
            Assert.Same(existing, artist.Donations[0]);
            var recorded = artist.Donations[1];
            Assert.NotSame(donation, recorded);
            Assert.Equal(30.5, recorded.Amount);
            Assert.Equal("Donor", recorded.DonorName);
            Assert.Equal("donor@example.com", recorded.DonorEmail);
            Assert.Equal(new DateTime(2026, 12, 23), recorded.Date);
            Assert.Null(recorded.DistributionDate);
            session.Verify(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(0.001)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.MaxValue)]
        public async Task RecordDonation_RejectsInvalidAmounts(double amount)
        {
            var artist = new Artist { Id = "artists/1" };
            var controller = CreateController(CreateSession(artist));
            var donation = ValidDonation();
            donation.Amount = amount;

            Assert.IsType<BadRequestObjectResult>(await controller.RecordDonation("artists/1", donation));
            Assert.Empty(artist.Donations);
        }

        [Theory]
        [InlineData("", "Donor", "donor@example.com")]
        [InlineData("artists/1", " ", "donor@example.com")]
        [InlineData("artists/1", "Donor", "")]
        [InlineData("artists/1", "Donor", "not-an-email")]
        public async Task RecordDonation_RejectsMissingOrInvalidDonorDetails(string artistId, string name, string email)
        {
            var artist = new Artist { Id = "artists/1" };
            var controller = CreateController(CreateSession(artist));
            var donation = ValidDonation();
            donation.DonorName = name;
            donation.DonorEmail = email;

            Assert.IsType<BadRequestObjectResult>(await controller.RecordDonation(artistId, donation));
            Assert.Empty(artist.Donations);
        }

        [Fact]
        public async Task RecordDonation_RejectsMissingDateAndInvalidModelState()
        {
            var artist = new Artist { Id = "artists/1" };
            var controller = CreateController(CreateSession(artist));
            var donation = ValidDonation();
            donation.Date = default(DateTime);
            Assert.IsType<BadRequestObjectResult>(await controller.RecordDonation("artists/1", donation));

            controller.ModelState.AddModelError("Date", "Invalid date");
            Assert.IsType<BadRequestObjectResult>(await controller.RecordDonation("artists/1", ValidDonation()));
            Assert.Empty(artist.Donations);
        }

        [Fact]
        public async Task RecordDonation_ReturnsNotFoundForUnknownArtist()
        {
            var session = new Mock<IAsyncDocumentSession>(MockBehavior.Strict);
            session.Setup(s => s.LoadAsync<Artist>("artists/missing", It.IsAny<CancellationToken>()))
                .ReturnsAsync((Artist)null);
            var controller = CreateController(session);

            Assert.IsType<NotFoundObjectResult>(await controller.RecordDonation("artists/missing", ValidDonation()));
        }

        [Fact]
        public async Task RecordDonation_DoesNotReportSuccessWhenPersistenceFails()
        {
            var session = CreateSession(new Artist { Id = "artists/1" });
            session.Setup(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Database unavailable"));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CreateController(session).RecordDonation("artists/1", ValidDonation()));
        }

        [Fact]
        public void RecordDonation_RequiresAdminRoleAndPost()
        {
            var method = typeof(ArtistsController).GetMethod("RecordDonation");
            Assert.NotNull(method);
            Assert.Equal(AppUser.AdminRole, method.GetCustomAttribute<AuthorizeAttribute>().Roles);
            Assert.NotNull(method.GetCustomAttribute<HttpPostAttribute>());
        }

        private static Donation ValidDonation()
        {
            return new Donation
            {
                Amount = 30.5,
                DonorName = "Donor",
                DonorEmail = "donor@example.com",
                Date = new DateTime(2026, 12, 23)
            };
        }

        private static Mock<IAsyncDocumentSession> CreateSession(Artist artist)
        {
            var session = new Mock<IAsyncDocumentSession>(MockBehavior.Strict);
            session.Setup(s => s.LoadAsync<Artist>("artists/1", It.IsAny<CancellationToken>()))
                .ReturnsAsync(artist);
            session.Setup(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            return session;
        }

        private static ArtistsController CreateController(Mock<IAsyncDocumentSession> session)
        {
            return new ArtistsController(session.Object, NullLogger<UsersController>.Instance);
        }
    }
}
