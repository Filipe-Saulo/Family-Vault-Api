using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.Transaction;
using FamilyVaultApi.Models.Dto.Responses.TransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.Service;
using FamilyVaultApi.UnitTests.Builders.Transaction;
using FamilyVaultApi.UnitTests.Helpers;
using FluentAssertions;
using Moq;
using System.Security;
using System.Security.Claims;

namespace FamilyVaultApi.UnitTests.Services
{
    public class TransactionServiceTests
    {
        private readonly Mock<ITransactionRepository> _repositoryMock;
        private readonly Mock<ICategoryRepository> _categoryRepositoryMock;
        private readonly Mock<ITransactionTypeRepository> _transactionTypeRepositoryMock;
        private readonly TransactionService _service;

        public TransactionServiceTests()
        {
            _repositoryMock = new Mock<ITransactionRepository>();
            _categoryRepositoryMock = new Mock<ICategoryRepository>();
            _transactionTypeRepositoryMock = new Mock<ITransactionTypeRepository>();

            _categoryRepositoryMock.Setup(x => x.GetPurposeCodeAsync(It.IsAny<int>())).ReturnsAsync(CategoryPurposeCode.Expense);
            _transactionTypeRepositoryMock.Setup(x => x.GetCodeAsync(It.IsAny<int>())).ReturnsAsync(TransactionTypeCode.Expense);
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(It.IsAny<int>())).ReturnsAsync("user-1");
            _repositoryMock.Setup(x => x.UserExistsAsync(It.IsAny<string>())).ReturnsAsync(true);
            _categoryRepositoryMock.Setup(x => x.IsAvailableToUserAsync(It.IsAny<int>(), It.IsAny<string>())).ReturnsAsync(true);
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync(It.IsAny<string>())).ReturnsAsync("BRL");

            _service = new TransactionService(_repositoryMock.Object, _categoryRepositoryMock.Object, _transactionTypeRepositoryMock.Object);
        }

        // ── Categoria disponível / usuário existente ─────────────────────────

        [Fact]
        public async Task CreateAsync_AsAdmin_WhenTargetUserDoesNotExist_ShouldThrowNotFoundException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithUserId("ghost").Build();
            _repositoryMock.Setup(x => x.UserExistsAsync("ghost")).ReturnsAsync(false);

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<NotFoundException>();
            _repositoryMock.Verify(x => x.AddAsync(It.IsAny<CreateTransactionDto>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CreateAsync_WhenCategoryIsNotGlobalNorOwnedByTheUser_ShouldThrowBadRequestException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithCategoryId(10).Build();
            _categoryRepositoryMock.Setup(x => x.IsAvailableToUserAsync(10, "user-1")).ReturnsAsync(false);

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            await act.Should().ThrowAsync<BadRequestException>();
            _repositoryMock.Verify(x => x.AddAsync(It.IsAny<CreateTransactionDto>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CreateAsync_AsAdmin_WhenCategoryIsNotAvailableToTargetUser_ShouldThrowBadRequestException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithUserId("target-user").WithCategoryId(10).Build();
            _categoryRepositoryMock.Setup(x => x.IsAvailableToUserAsync(10, "target-user")).ReturnsAsync(false);

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<BadRequestException>();
        }

        [Fact]
        public async Task UpdateAsync_WhenCategoryIsNotAvailableToTransactionOwner_ShouldThrowBadRequestException()
        {
            var dto = UpdateTransactionDtoBuilder.New().WithCategoryId(10).Build();
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(9)).ReturnsAsync("user-1");
            _categoryRepositoryMock.Setup(x => x.IsAvailableToUserAsync(10, "user-1")).ReturnsAsync(false);

            Func<Task> act = () => _service.UpdateAsync(9, dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            await act.Should().ThrowAsync<BadRequestException>();
            _repositoryMock.Verify(x => x.UpdateAsync(It.IsAny<int>(), It.IsAny<UpdateTransactionDto>()), Times.Never);
        }

        // ── CreateAsync ──────────────────────────────────────────────────────

        [Fact]
        public async Task CreateAsync_WhenDtoIsNull_ShouldThrowArgumentNullException()
        {
            Func<Task> act = () => _service.CreateAsync(null!, ClaimsPrincipalTestHelper.CreateUser());

            await act.Should().ThrowAsync<ArgumentNullException>();
        }

        [Fact]
        public async Task CreateAsync_AsUser_ShouldOverrideUserIdWithCallerId()
        {
            var dto = CreateTransactionDtoBuilder.New().WithUserId("outro-user").Build();
            var expected = new TransactionResponseDto();

            _repositoryMock
                .Setup(x => x.AddAsync(It.Is<CreateTransactionDto>(d => d.UserId == "user-1"), It.IsAny<string>()))
                .ReturnsAsync(expected);

            var result = await _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            result.Should().Be(expected);
            dto.UserId.Should().Be("user-1");
            _repositoryMock.Verify(x => x.AddAsync(It.Is<CreateTransactionDto>(d => d.UserId == "user-1"), It.IsAny<string>()), Times.Once);
        }

        [Fact]
        public async Task CreateAsync_AsAdmin_WithoutUserId_ShouldThrowBadRequestException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithUserId(null).Build();

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<BadRequestException>()
                .WithMessage("*UserId*");
        }

        [Fact]
        public async Task CreateAsync_AsAdmin_WithUserId_ShouldKeepProvidedUserId()
        {
            var dto = CreateTransactionDtoBuilder.New().WithUserId("target-user").Build();
            var expected = new TransactionResponseDto();

            _repositoryMock
                .Setup(x => x.AddAsync(It.Is<CreateTransactionDto>(d => d.UserId == "target-user"), It.IsAny<string>()))
                .ReturnsAsync(expected);

            var result = await _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            result.Should().Be(expected);
        }

        [Fact]
        public async Task CreateAsync_WhenCategoryNotFound_ShouldThrowNotFoundException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithCategoryId(99).Build();
            _categoryRepositoryMock.Setup(x => x.GetPurposeCodeAsync(99)).ReturnsAsync((CategoryPurposeCode?)null);

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<NotFoundException>();
        }

        [Fact]
        public async Task CreateAsync_WhenTransactionTypeNotFound_ShouldThrowNotFoundException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithTransactionTypeId(99).Build();
            _transactionTypeRepositoryMock.Setup(x => x.GetCodeAsync(99)).ReturnsAsync((TransactionTypeCode?)null);

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<NotFoundException>();
        }

        [Fact]
        public async Task CreateAsync_WhenCategoryPurposeIsIncompatibleWithTransactionType_ShouldThrowBadRequestException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithCategoryId(1).WithTransactionTypeId(2).Build();
            _categoryRepositoryMock.Setup(x => x.GetPurposeCodeAsync(1)).ReturnsAsync(CategoryPurposeCode.Income);
            _transactionTypeRepositoryMock.Setup(x => x.GetCodeAsync(2)).ReturnsAsync(TransactionTypeCode.Expense);

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<BadRequestException>();
            _repositoryMock.Verify(x => x.AddAsync(It.IsAny<CreateTransactionDto>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CreateAsync_WhenCategoryPurposeMatchesTransactionType_ShouldCreate()
        {
            var dto = CreateTransactionDtoBuilder.New().WithCategoryId(1).WithTransactionTypeId(2).Build();
            var expected = new TransactionResponseDto();
            _categoryRepositoryMock.Setup(x => x.GetPurposeCodeAsync(1)).ReturnsAsync(CategoryPurposeCode.Income);
            _transactionTypeRepositoryMock.Setup(x => x.GetCodeAsync(2)).ReturnsAsync(TransactionTypeCode.Income);
            _repositoryMock.Setup(x => x.AddAsync(dto, It.IsAny<string>())).ReturnsAsync(expected);

            var result = await _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin());

            result.Should().Be(expected);
        }

        // ── Moeda do dono ────────────────────────────────────────────────────

        [Fact]
        public async Task CreateAsync_AsUser_ShouldCreateInTheOwnersCurrency()
        {
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("user-1")).ReturnsAsync("EUR");
            var dto = CreateTransactionDtoBuilder.New().WithAmount(10.50m).Build();
            _repositoryMock.Setup(x => x.AddAsync(It.IsAny<CreateTransactionDto>(), It.IsAny<string>())).ReturnsAsync(new TransactionResponseDto());

            await _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            _repositoryMock.Verify(x => x.AddAsync(dto, "EUR"), Times.Once);
        }

        [Fact]
        public async Task CreateAsync_AsAdminForAnotherUser_ShouldUseThatUsersCurrencyNotTheAdmins()
        {
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("target-user")).ReturnsAsync("USD");
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("admin-1")).ReturnsAsync("GBP");
            var dto = CreateTransactionDtoBuilder.New().WithUserId("target-user").WithAmount(10m).Build();
            _repositoryMock.Setup(x => x.AddAsync(It.IsAny<CreateTransactionDto>(), It.IsAny<string>())).ReturnsAsync(new TransactionResponseDto());

            await _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateAdmin("admin-1"));

            _repositoryMock.Verify(x => x.AddAsync(dto, "USD"), Times.Once);
        }

        [Fact]
        public async Task CreateAsync_WhenTheCurrencyHasNoCents_ShouldRejectAmountWithCents()
        {
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("user-1")).ReturnsAsync("JPY");
            var dto = CreateTransactionDtoBuilder.New().WithAmount(100.50m).Build();

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            await act.Should().ThrowAsync<BadRequestException>();
            _repositoryMock.Verify(x => x.AddAsync(It.IsAny<CreateTransactionDto>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CreateAsync_WhenTheCurrencyHasNoCents_ShouldAcceptAWholeAmount()
        {
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("user-1")).ReturnsAsync("JPY");
            var dto = CreateTransactionDtoBuilder.New().WithAmount(1500m).Build();
            _repositoryMock.Setup(x => x.AddAsync(It.IsAny<CreateTransactionDto>(), It.IsAny<string>())).ReturnsAsync(new TransactionResponseDto());

            await _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            _repositoryMock.Verify(x => x.AddAsync(dto, "JPY"), Times.Once);
        }

        [Fact]
        public async Task CreateAsync_WithMoreThanTwoDecimalsInBrl_ShouldThrowBadRequestException()
        {
            var dto = CreateTransactionDtoBuilder.New().WithAmount(10.005m).Build();

            Func<Task> act = () => _service.CreateAsync(dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            await act.Should().ThrowAsync<BadRequestException>();
        }

        // ── GetAllAsync ──────────────────────────────────────────────────────

        [Fact]
        public async Task GetAllAsync_WhenQueryIsNull_ShouldUseDefaultQuery()
        {
            var expected = new PagedResult<TransactionResponseDto>();

            _repositoryMock
                .Setup(x => x.GetAllAsync(It.IsAny<TransactionQueryRequestDto>()))
                .ReturnsAsync(expected);

            var result = await _service.GetAllAsync(null!, ClaimsPrincipalTestHelper.CreateAdmin());

            result.Should().Be(expected);
            _repositoryMock.Verify(x => x.GetAllAsync(It.IsAny<TransactionQueryRequestDto>()), Times.Once);
        }

        [Fact]
        public async Task GetAllAsync_AsUserWithoutUidClaim_ShouldThrowSecurityExceptionAndNotQuery()
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.Role, "User") }, "Test"));

            Func<Task> act = () => _service.GetAllAsync(new TransactionQueryRequestDto(), principal);

            await act.Should().ThrowAsync<SecurityException>();
            _repositoryMock.Verify(x => x.GetAllAsync(It.IsAny<TransactionQueryRequestDto>()), Times.Never);
        }

        [Fact]
        public async Task GetAllAsync_AsUser_ShouldOverrideUserIdWithCallerId()
        {
            var query = new TransactionQueryRequestDto { UserId = "outro-usuario" };
            TransactionQueryRequestDto? captured = null;
            CaptureQuery(q => captured = q);

            await _service.GetAllAsync(query, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            captured!.UserId.Should().Be("user-1");
        }

        [Fact]
        public async Task GetAllAsync_AsAdministrator_ShouldKeepQueryUserId()
        {
            TransactionQueryRequestDto? captured = null;
            CaptureQuery(q => captured = q);

            await _service.GetAllAsync(new TransactionQueryRequestDto { UserId = "alvo" }, ClaimsPrincipalTestHelper.CreateAdmin());
            captured!.UserId.Should().Be("alvo");

            await _service.GetAllAsync(new TransactionQueryRequestDto { UserId = null }, ClaimsPrincipalTestHelper.CreateAdmin());
            captured!.UserId.Should().BeNull();
        }

        [Fact]
        public async Task GetAllAsync_WithManageTransactionsPermission_ShouldKeepQueryUserId()
        {
            TransactionQueryRequestDto? captured = null;
            CaptureQuery(q => captured = q);
            var caller = ClaimsPrincipalTestHelper.CreateUserWithPermission("user-1", PermissionCode.ManageTransactions);

            await _service.GetAllAsync(new TransactionQueryRequestDto { UserId = "alvo" }, caller);

            captured!.UserId.Should().Be("alvo");
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(-5, 1)]
        [InlineData(3, 3)]
        public async Task GetAllAsync_PageNumber_ShouldBeNormalizedBeforeRepository(int input, int expected)
        {
            TransactionQueryRequestDto? captured = null;
            CaptureQuery(q => captured = q);

            await _service.GetAllAsync(new TransactionQueryRequestDto { PageNumber = input }, ClaimsPrincipalTestHelper.CreateAdmin());

            captured!.PageNumber.Should().Be(expected);
        }

        [Theory]
        [InlineData(0, 20)]
        [InlineData(-1, 20)]
        [InlineData(101, 100)]
        [InlineData(1000, 100)]
        [InlineData(50, 50)]
        [InlineData(100, 100)]
        public async Task GetAllAsync_PageSize_ShouldBeNormalizedBeforeRepository(int input, int expected)
        {
            TransactionQueryRequestDto? captured = null;
            CaptureQuery(q => captured = q);

            await _service.GetAllAsync(new TransactionQueryRequestDto { PageSize = input }, ClaimsPrincipalTestHelper.CreateAdmin());

            captured!.PageSize.Should().Be(expected);
        }

        private void CaptureQuery(Action<TransactionQueryRequestDto> capture)
            => _repositoryMock.Setup(x => x.GetAllAsync(It.IsAny<TransactionQueryRequestDto>()))
                .Callback(capture)
                .ReturnsAsync(new PagedResult<TransactionResponseDto>());

        // ── UpdateAsync ──────────────────────────────────────────────────────

        [Fact]
        public async Task UpdateAsync_WhenDtoIsNull_ShouldThrowArgumentNullException()
        {
            Func<Task> act = () => _service.UpdateAsync(1, null!, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<ArgumentNullException>();
        }

        [Fact]
        public async Task UpdateAsync_AsAdmin_ShouldBypassOwnershipAndReturnRepositoryResult()
        {
            var dto = UpdateTransactionDtoBuilder.New().Build();
            var expected = new TransactionResponseDto { TransactionId = 9 };

            _repositoryMock.Setup(x => x.UpdateAsync(9, dto)).ReturnsAsync(expected);

            var result = await _service.UpdateAsync(9, dto, ClaimsPrincipalTestHelper.CreateAdmin());

            result.Should().Be(expected);
            _repositoryMock.Verify(x => x.UpdateAsync(9, dto), Times.Once);
            _categoryRepositoryMock.Verify(x => x.IsAvailableToUserAsync(dto.CategoryId, "user-1"), Times.Once);
        }

        [Fact]
        public async Task UpdateAsync_WhenCategoryPurposeIsIncompatibleWithTransactionType_ShouldThrowBadRequestException()
        {
            var dto = UpdateTransactionDtoBuilder.New().WithCategoryId(1).WithTransactionTypeId(2).Build();
            _categoryRepositoryMock.Setup(x => x.GetPurposeCodeAsync(1)).ReturnsAsync(CategoryPurposeCode.Income);
            _transactionTypeRepositoryMock.Setup(x => x.GetCodeAsync(2)).ReturnsAsync(TransactionTypeCode.Expense);

            Func<Task> act = () => _service.UpdateAsync(9, dto, ClaimsPrincipalTestHelper.CreateAdmin());

            await act.Should().ThrowAsync<BadRequestException>();
            _repositoryMock.Verify(x => x.UpdateAsync(It.IsAny<int>(), It.IsAny<UpdateTransactionDto>()), Times.Never);
        }

        [Fact]
        public async Task UpdateAsync_WhenCallerIsOwner_ShouldSucceed()
        {
            var dto = UpdateTransactionDtoBuilder.New().Build();
            var expected = new TransactionResponseDto { TransactionId = 9 };
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(9)).ReturnsAsync("user-1");
            _repositoryMock.Setup(x => x.UpdateAsync(9, dto)).ReturnsAsync(expected);

            var result = await _service.UpdateAsync(9, dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            result.Should().Be(expected);
        }

        [Fact]
        public async Task UpdateAsync_WhenCallerIsNotOwnerAndHasNoPermission_ShouldThrowSecurityException()
        {
            var dto = UpdateTransactionDtoBuilder.New().Build();
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(9)).ReturnsAsync("other-user");

            Func<Task> act = () => _service.UpdateAsync(9, dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            await act.Should().ThrowAsync<SecurityException>();
            _repositoryMock.Verify(x => x.UpdateAsync(It.IsAny<int>(), It.IsAny<UpdateTransactionDto>()), Times.Never);
        }

        [Fact]
        public async Task UpdateAsync_WhenCallerHasManageTransactionsPermission_ShouldBypassOwnership()
        {
            var dto = UpdateTransactionDtoBuilder.New().Build();
            var expected = new TransactionResponseDto { TransactionId = 9 };
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(9)).ReturnsAsync("other-user");
            _repositoryMock.Setup(x => x.UpdateAsync(9, dto)).ReturnsAsync(expected);

            var result = await _service.UpdateAsync(9, dto, ClaimsPrincipalTestHelper.CreateUserWithPermission("user-1", PermissionCode.ManageTransactions));

            result.Should().Be(expected);
            _categoryRepositoryMock.Verify(x => x.IsAvailableToUserAsync(dto.CategoryId, "other-user"), Times.Once);
        }

        [Fact]
        public async Task UpdateAsync_WhenTransactionNotFoundForNonPrivilegedCaller_ShouldThrowNotFoundException()
        {
            var dto = UpdateTransactionDtoBuilder.New().Build();
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(9)).ReturnsAsync((string?)null);

            Func<Task> act = () => _service.UpdateAsync(9, dto, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            await act.Should().ThrowAsync<NotFoundException>();
        }

        // ── DeleteAsync ──────────────────────────────────────────────────────

        [Fact]
        public async Task DeleteAsync_AsAdmin_ShouldBypassOwnershipAndDelegateToRepository()
        {
            await _service.DeleteAsync(3, ClaimsPrincipalTestHelper.CreateAdmin());

            _repositoryMock.Verify(x => x.DeleteAsync(3), Times.Once);
            _repositoryMock.Verify(x => x.GetOwnerUserIdAsync(It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task DeleteAsync_WhenCallerIsOwner_ShouldDelegateToRepository()
        {
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(3)).ReturnsAsync("user-1");

            await _service.DeleteAsync(3, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            _repositoryMock.Verify(x => x.DeleteAsync(3), Times.Once);
        }

        [Fact]
        public async Task DeleteAsync_WhenCallerIsNotOwnerAndHasNoPermission_ShouldThrowSecurityException()
        {
            _repositoryMock.Setup(x => x.GetOwnerUserIdAsync(3)).ReturnsAsync("other-user");

            Func<Task> act = () => _service.DeleteAsync(3, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            await act.Should().ThrowAsync<SecurityException>();
            _repositoryMock.Verify(x => x.DeleteAsync(It.IsAny<int>()), Times.Never);
        }

        // -- GetAllAsync: filtros repassados ao repository ---------------------

        [Fact]
        public async Task GetAllAsync_WhenDescriptionAndDatesProvided_ShouldPassThemUnchangedToRepository()
        {
            var query = new TransactionQueryRequestDto
            {
                Description = "mercado",
                StartDate = new DateOnly(2026, 3, 1),
                EndDate = new DateOnly(2026, 3, 31)
            };
            TransactionQueryRequestDto? received = null;

            _repositoryMock
                .Setup(x => x.GetAllAsync(It.IsAny<TransactionQueryRequestDto>()))
                .Callback<TransactionQueryRequestDto>(q => received = q)
                .ReturnsAsync(new PagedResult<TransactionResponseDto>());

            await _service.GetAllAsync(query, ClaimsPrincipalTestHelper.CreateAdmin());

            received.Should().NotBeNull();
            received!.Description.Should().Be("mercado");
            received.StartDate.Should().Be(new DateOnly(2026, 3, 1));
            received.EndDate.Should().Be(new DateOnly(2026, 3, 31));
        }

        [Fact]
        public async Task GetAllAsync_WhenOnlyStartDateProvided_ShouldKeepEndDateNull()
        {
            var query = new TransactionQueryRequestDto { StartDate = new DateOnly(2026, 3, 1) };
            TransactionQueryRequestDto? received = null;

            _repositoryMock
                .Setup(x => x.GetAllAsync(It.IsAny<TransactionQueryRequestDto>()))
                .Callback<TransactionQueryRequestDto>(q => received = q)
                .ReturnsAsync(new PagedResult<TransactionResponseDto>());

            await _service.GetAllAsync(query, ClaimsPrincipalTestHelper.CreateAdmin());

            received!.StartDate.Should().Be(new DateOnly(2026, 3, 1));
            received.EndDate.Should().BeNull();
        }
    }
}
