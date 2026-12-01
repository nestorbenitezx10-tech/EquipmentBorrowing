using EquipmentBorrowing.Application.Interfaces;
using EquipmentBorrowing.Domain.Entities;

namespace EquipmentBorrowing.Application.Services;

public class ReturnEquipmentService
{
    private readonly IBorrowingRepository _borrowingRepository;
    private readonly TimeProvider _clock;

    public ReturnEquipmentService(IBorrowingRepository borrowingRepository, TimeProvider? clock = null)
    {
        _borrowingRepository = borrowingRepository;
        _clock = clock ?? TimeProvider.System;
    }

    public Task<OpResult> ReturnAsync(string borrowingId, CancellationToken cancellationToken = default) =>
        _borrowingRepository.ReturnAsync(
            borrowingId,
            DateOnly.FromDateTime(_clock.GetLocalNow().DateTime),
            cancellationToken);
}
