using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.Extensions.Logging;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Add
{
    public sealed class AddPricingSchemaCommandHandler
      : ICommandHandler<AddPricingSchemaCommand>
    {
        private readonly IGenericRepository<PricingScheme> _repository;
        private readonly ILogger<AddPricingSchemaCommandHandler> _logger;

        public AddPricingSchemaCommandHandler(
            IGenericRepository<PricingScheme> repository,
            ILogger<AddPricingSchemaCommandHandler> logger)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<Result> Handle(
            AddPricingSchemaCommand request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // 1) Build PricingScheme entity based on request
                var pricingScheme = BuildPricingScheme(request);

                // 2) Persist
                await _repository.AddAsync(pricingScheme, cancellationToken);
                await _repository.SaveChangesAsync(cancellationToken);

                _logger.LogInformation(
                    "Pricing scheme '{Name}' added successfully at {DateTimeUtc}.",
                    pricingScheme.Name,
                    DateTime.UtcNow);

                return Result.Ok();
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("AddPricingSchema operation was canceled.");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Unexpected error while adding pricing scheme. Name: {Name}, DurationType: {DurationType}, IsRepeated: {IsRepeated}.",
                    request.Name,
                    request.DurationType,
                    request.IsRepeated);

                return Result.Fail(
                    new Error(
                        Code: "PricingScheme.Add.Unexpected",
                        Message: ErrorMessage.PricingSchemeAddUnexpected,
                        Type: ErrorType.Infrastructure));
            }
        }

        private static PricingScheme BuildPricingScheme(AddPricingSchemaCommand request) =>
            request.ResolveType() switch
            {
                PricingSchemeType.Exit => PricingScheme.CreateExit(request.Name, request.Price, request.TotalHours!.Value),
                PricingSchemeType.Subscription => PricingScheme.CreateSubscription(request.Name, request.DurationType,
                    request.StartTime, request.EndTime, request.Price, request.TotalDays, request.TotalHours),
                _ => throw new InvalidOperationException("Unsupported pricing category for this endpoint.")
            };
    }
}
