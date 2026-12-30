require_relative 'base'

module SketchupLink
  module Commands
    # Creates a panel at the model root or inside a PanelContainer (container_id).
    class AddPanel < Base
      def execute(request)
        require_keys_with_optional(
          request,
          %i[command height_mm session_token thickness_mm width_mm],
          %i[x_mm y_mm z_mm container_id name]
        )
        authenticate(request)

        panel = create_panel(
          width_mm: request[:width_mm],
          height_mm: request[:height_mm],
          thickness_mm: request[:thickness_mm],
          x_mm: request.fetch(:x_mm, 0),
          y_mm: request.fetch(:y_mm, 0),
          z_mm: request.fetch(:z_mm, 0),
          container_id: request[:container_id],
          name: request[:name]
        )
        response('add_panel', object: panel.to_h)
      end

      # create_geometry: false creates the geometry inside the caller's operation.
      def create_panel(width_mm:, height_mm:, thickness_mm:, x_mm: 0, y_mm: 0, z_mm: 0,
                       container_id: nil, name: nil, start_operation: true)
        validate_number!(x_mm, 'x_mm')
        validate_number!(y_mm, 'y_mm')
        validate_number!(z_mm, 'z_mm')
        validate_positive_number!(width_mm, 'width_mm')
        validate_positive_number!(height_mm, 'height_mm')
        validate_positive_number!(thickness_mm, 'thickness_mm')
        unless name.nil? || (name.is_a?(String) && name.strip.length.between?(1, Panel::MAX_NAME_LENGTH))
          raise ArgumentError, "name must contain 1 through #{Panel::MAX_NAME_LENGTH} characters."
        end
        container = container!(container_id) unless container_id.nil?
        resolved_name = name ? name.strip : Panel.next_default_name(container)

        panel = Panel.new(
          id: "panel-#{SecureRandom.hex(8)}",
          name: resolved_name,
          x_mm: x_mm,
          y_mm: y_mm,
          z_mm: z_mm,
          width_mm: width_mm,
          height_mm: height_mm,
          thickness_mm: thickness_mm,
          container_id: container&.id,
          create_geometry: false
        )
        panel.sync_geometry(start_operation)
        SketchupLink.add_object(panel)
        container&.register_panel(panel)
        panel
      end
    end
  end
end
